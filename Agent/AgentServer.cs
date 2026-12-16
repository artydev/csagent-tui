using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace CsAgentTui;

public sealed class StartException(string message) : Exception(message);

/// <summary>
/// A <c>csagent --api</c> of our own, on a free local port and with a key made for this run, so that no
/// other program of the machine can use it. It is stopped with the interface.
/// </summary>
public sealed class AgentServer : IDisposable
{
    private readonly Process _process;
    private readonly StringBuilder _output = new();

    public Uri Url { get; }
    public string Key { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

    private AgentServer(string path, string[] args)
    {
        var port = FreePort();
        Url = new Uri($"http://localhost:{port}");

        var start = new ProcessStartInfo(path)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,     // the keyboard is ours
            RedirectStandardOutput = true,    // and so is the screen
            RedirectStandardError = true,
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        start.ArgumentList.Add("--api");
        start.ArgumentList.Add("--port");
        start.ArgumentList.Add(port.ToString());
        start.Environment["CSAGENT_API_KEY"] = Key;

        _process = new Process { StartInfo = start };
        _process.OutputDataReceived += (_, line) => Keep(line.Data);
        _process.ErrorDataReceived += (_, line) => Keep(line.Data);
        try { _process.Start(); }
        catch (System.ComponentModel.Win32Exception ex) { throw new StartException($"cannot start '{path}': {ex.Message}"); }
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
    }

    public static async Task<AgentServer> StartAsync(string[] args)
    {
        foreach (var owned in (string[])["--api", "--ui", "--leanui", "--prompt", "--workflow", "--port", "-p", "--host", "--api-key"])
            if (args.Contains(owned))
                throw new StartException($"{owned} cannot be used here (use csagent itself, or --url to connect to a running server)");

        // csagent 0.9.23 ignores --dry-run in API mode: passing it on would change files for real.
        if (args.Contains("--dry-run"))
            throw new StartException("--dry-run has no effect with csagent --api: use csagent --dry-run instead");

        var server = new AgentServer(Find(), args);
        try
        {
            using var client = new ChatClient(server.Url, server.Key);
            var clock = Stopwatch.StartNew();
            while (!await client.IsReadyAsync())
            {
                if (server._process.HasExited)
                    throw new StartException($"csagent stopped at once (code {server._process.ExitCode}).\n{server.Output()}");
                if (clock.Elapsed > TimeSpan.FromSeconds(30))
                    throw new StartException($"csagent does not answer on {server.Url}.\n{server.Output()}");
                await Task.Delay(100);
            }
            return server;
        }
        catch
        {
            server.Dispose();
            throw;
        }
    }

    /// <summary>CSAGENT_EXE, else next to this program, else the PATH.</summary>
    private static string Find()
    {
        if (Environment.GetEnvironmentVariable("CSAGENT_EXE") is { Length: > 0 } given)
            return File.Exists(given) ? given : throw new StartException($"CSAGENT_EXE: no file '{given}'");

        string[] names = OperatingSystem.IsWindows() ? ["CsAgent.exe"] : ["CsAgent", "csagent"];
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Prepend(AppContext.BaseDirectory);
        foreach (var folder in folders)
            foreach (var name in names)
                if (Path.Combine(folder.Trim('"'), name) is var path && File.Exists(path)) return path;
        throw new StartException("csagent not found: put CsAgent.exe next to csagent-tui or in the PATH, or set CSAGENT_EXE to its path");
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private void Keep(string? line)
    {
        if (line is null) return;
        lock (_output) if (_output.Length < 20_000) _output.AppendLine(line);
    }

    private string Output()
    {
        lock (_output) return _output.ToString().Trim();
    }

    public void Dispose()
    {
        try { if (!_process.HasExited) _process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
        _process.Dispose();
    }
}
