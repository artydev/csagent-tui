namespace CsAgentTui;

/// <summary>
/// Which session is open. A csagent server holds one conversation, so opening another session starts another
/// server on it, and then stops the one before.
/// </summary>
public sealed class SessionManager : IDisposable
{
    private readonly string[] _args;   // the csagent options, without the session
    private AgentServer? _server;
    private Task _pending = Task.CompletedTask;

    public ChatClient Client { get; }
    public string? Current { get; private set; }

    /// <summary>False with --url: the sessions are those of a server we did not start.</summary>
    public bool CanSwitch { get; private init; } = true;

    private SessionManager(string[] args, string? current, AgentServer? server, ChatClient client) =>
        (_args, Current, _server, Client) = (args, current, server, client);

    public static async Task<SessionManager> StartAsync(string[] args)
    {
        var (name, rest) = Split(args);
        var server = await AgentServer.StartAsync([.. rest, "--mem", name]);
        return new(rest, name, server, new ChatClient(server.Url, server.Key, sameFolder: true));
    }

    public static async Task<SessionManager> ConnectAsync(Uri url, string? key)
    {
        var client = new ChatClient(url, key);
        await client.CheckAsync();
        return new([], null, null, client) { CanSwitch = false };
    }

    /// <summary>Another one with the same options, and no session open yet.</summary>
    public SessionManager Another() => new(_args, null, null, new ChatClient(new Uri("http://localhost"), null, sameFolder: true));

    /// <summary>Opens a session, new or not. When it fails, the one before stays open.</summary>
    public Task OpenAsync(string name) => _pending = SwitchAsync(name);

    private async Task SwitchAsync(string name)
    {
        var server = await AgentServer.StartAsync([.. _args, "--mem", name]);
        Client.Connect(server.Url, server.Key);
        _server?.Dispose();
        _server = server;
        Current = name;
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
