namespace CsAgentTui;

/// <summary>
/// Which session is open. A csagent server holds one conversation, so opening another session starts another
/// server on it, and then stops the one before.
/// </summary>
public sealed class SessionManager : IDisposable
{
    private readonly string[] _args;   // the csagent options, without the session
    private readonly Dictionary<string, string> _mcp;   // --mcp-for: the MCP file of some sessions
    private AgentServer? _server;
    private Task _pending = Task.CompletedTask;

    public ChatClient Client { get; }
    public string? Current { get; private set; }

    /// <summary>False with --url: the sessions are those of a server we did not start.</summary>
    public bool CanSwitch { get; private init; } = true;

    /// <summary>The MCP file given to the open session with --mcp-for, or null.</summary>
    public string? McpFile => Current is { } name ? _mcp.GetValueOrDefault(name) : null;

    private SessionManager(string[] args, Dictionary<string, string> mcp, string? current, AgentServer? server, ChatClient client) =>
        (_args, _mcp, Current, _server, Client) = (args, mcp, current, server, client);

    public static async Task<SessionManager> StartAsync(string[] args)
    {
        var mcp = McpFiles(ref args);
        var (name, rest) = Split(args);
        var server = await AgentServer.StartAsync(Options(rest, mcp, name));
        return new(rest, mcp, name, server, new ChatClient(server.Url, server.Key, sameFolder: true));
    }

    public static async Task<SessionManager> ConnectAsync(Uri url, string? key)
    {
        var client = new ChatClient(url, key);
        await client.CheckAsync();
        return new([], [], null, null, client) { CanSwitch = false };
    }

    /// <summary>Another one with the same options, and no session open yet.</summary>
    public SessionManager Another() => new(_args, _mcp, null, null, new ChatClient(new Uri("http://localhost"), null, sameFolder: true));

    /// <summary>Opens a session, new or not. When it fails, the one before stays open.</summary>
    public Task OpenAsync(string name) => _pending = SwitchAsync(name);

    private async Task SwitchAsync(string name)
    {
        var server = await AgentServer.StartAsync(Options(_args, _mcp, name));
        Client.Connect(server.Url, server.Key);
        _server?.Dispose();
        _server = server;
        Current = name;
    }

    /// <summary>The options for one session. Its own MCP file takes the place of the general one: csagent reads a single file.</summary>
    private static string[] Options(string[] args, Dictionary<string, string> mcp, string name)
    {
        if (!mcp.TryGetValue(name, out var file)) return [.. args, "--mem", name];
        var kept = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--mcp-config") { i++; continue; }
            kept.Add(args[i]);
            if (TakesValue(args[i]) && i + 1 < args.Length) kept.Add(args[++i]);
        }
        return [.. kept, "--mcp-config", file, "--mem", name];
    }

    /// <summary>Takes <c>--mcp-for session=file</c>, which is ours, out of the options.</summary>
    private static Dictionary<string, string> McpFiles(ref string[] args)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var rest = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] != "--mcp-for")
            {
                rest.Add(args[i]);
                if (TakesValue(args[i]) && i + 1 < args.Length) rest.Add(args[++i]);
                continue;
            }
            var value = i + 1 < args.Length ? args[++i] : "";
            var equal = value.IndexOf('=');
            var (name, file) = equal < 0 ? ("", "") : (value[..equal].Trim(), value[(equal + 1)..].Trim());
            if (name.Length == 0 || file.Length == 0) throw new StartException("--mcp-for wants a session and its file: --mcp-for web=web.json");
            if (!File.Exists(file)) throw new StartException($"--mcp-for {name}: no file '{file}'");
            if (!files.TryAdd(name, Path.GetFullPath(file))) throw new StartException($"--mcp-for is given twice for the session '{name}'");
        }
        args = [.. rest];
        return files;
    }

    /// <summary>The session named in the options, as csagent reads them (--mem, --session, or a bare name), and the other options.</summary>
    private static (string Name, string[] Others) Split(string[] args)
    {
        string? named = null, bare = null;
        var rest = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] is "--mem" or "--session" && i + 1 < args.Length) { named ??= args[++i]; continue; }
            if (!args[i].StartsWith('-')) { bare ??= args[i]; continue; }
            rest.Add(args[i]);
            if (TakesValue(args[i]) && i + 1 < args.Length) rest.Add(args[++i]);
        }
        var name = (named ?? bare ?? "").Trim().TrimEnd('/', '\\');
        if (name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) name = name[..^5];
        return (name.Length > 0 ? name : Sessions.DefaultName, [.. rest]);
    }

    private static bool TakesValue(string option) => option is
        "--model" or "--mcp" or "--mcp-url" or "--mcp-stdio" or "--mcp-header" or "--mcp-config" or "--max-retries" or "--retry-delay"
        or "--task" or "--prop" or "--endpoint" or "--vision-model" or "--code-model" or "--chat-model" or "--explain-routing"
        or "--rules" or "--lang" or "--context-chars" or "--compress-threshold"
        or "--port" or "-p" or "--host" or "--api-key" or "--prompt" or "--workflow";

    public void Dispose()
    {
        // Quitting while a session opens: its server must not be left behind.
        try { _pending.Wait(TimeSpan.FromSeconds(35)); } catch (AggregateException) { }
        Client.Dispose();
        _server?.Dispose();
    }
}

/// <summary>What the tabs have open. The first tab comes with the program, and the others have the same csagent options.</summary>
public sealed class Workspace(SessionManager first) : IDisposable
{
    private readonly List<SessionManager> _open = [first];
    private readonly List<Task> _closing = [];

    public SessionManager First => _open[0];

    public SessionManager Add()
    {
        var manager = _open[0].Another();
        _open.Add(manager);
        return manager;
    }

    public void Close(SessionManager manager)
    {
        _open.Remove(manager);
        _closing.Add(Task.Run(manager.Dispose));
    }

    /// <summary>Stops the requests that are running, and gives the agents a moment to save their conversations.</summary>
    public async Task StopAsync()
    {
        var busy = _open.Where(m => m.Client.IsBusy).ToList();
        if (busy.Count == 0) return;
        // Closing the request is what stops an agent.
        await Task.WhenAll(busy.Select(m => m.Client.CloseAsync()));
        if (busy.Any(m => m.CanSwitch)) await Task.Delay(TimeSpan.FromSeconds(2));
    }

    public void Dispose() => Task.WaitAll([.. _closing, .. _open.Select(m => Task.Run(m.Dispose))]);
}
