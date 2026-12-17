using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CsAgentTui;

public enum EntryKind { User, Assistant, Detail, Call, Output, Failed, Warning, Danger, Error, Success }

/// <summary>What <see cref="ChatClient"/> needs from the screen. Called from any thread.</summary>
public interface IChatView
{
    void Add(EntryKind kind, string text);
    void SetStatus(string text);
    void SetModel(string name);
    /// <summary>The question waiting for a yes or a no, with the change it is about; null once it is answered.</summary>
    void SetQuestion(string? question, FileChange? change = null);
    /// <summary>The start of a change, kept in the transcript.</summary>
    void AddChange(FileChange change, int lines, bool allowed);
}

/// <summary>One conversation with <c>csagent --api</c>: requests out, server-sent events in. It knows nothing of Termina.</summary>
public sealed class ChatClient : IDisposable
{
    /// <summary>Lines of a tool call or of a change shown in the transcript, and of a tool output (Ctrl+O shows it whole).</summary>
    private const int ShownLines = 12, ShownOutput = 3;

    private HttpClient _http;
    private readonly Lock _lock = new();
    private readonly Stopwatch _clock = new();
    private CancellationTokenSource? _run;
    private Task _current = Task.CompletedTask;
    private string? _asking;
    private (string Name, string Args) _lastCall;
    private bool _callPending;       // the last call is not shown yet (see "call")
    private FileChange? _change;
    private FileChange? _lastOutput;
    private readonly bool _sameFolder;

    public Uri Url { get; private set; }
    public IChatView? View { get; set; }

    /// <param name="sameFolder">Whether the server works in this program's folder, so that its files can be read here.</param>
    public ChatClient(Uri url, string? key, bool sameFolder = false)
    {
        _sameFolder = sameFolder;
        Url = url;
        _http = Http(url, key);
    }

    /// <summary>Goes on with another server, between two turns.</summary>
    public void Connect(Uri url, string? key)
    {
        if (IsBusy) throw new InvalidOperationException("A turn is running.");
        var before = _http;
        (Url, _http, _lastCall) = (url, Http(url, key), default);
        lock (_lock) _lastOutput = null;
        before.Dispose();
    }

    private static HttpClient Http(Uri url, string? key)
    {
        // A company proxy must never see requests for this machine.
        var http = new HttpClient(new SocketsHttpHandler { UseProxy = !url.IsLoopback })
        {
            BaseAddress = url,
            Timeout = Timeout.InfiniteTimeSpan,   // a turn lasts as long as it lasts: Esc stops it
        };
        if (!string.IsNullOrEmpty(key)) http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return http;
    }

    /// <summary>Whether the last turn went to its end: not stopped, and without an error.</summary>
    public bool WentWell { get; private set; } = true;

    public bool IsBusy { get { lock (_lock) return _run is not null; } }
    /// <summary>The last tool output, whole.</summary>
    public FileChange? LastOutput { get { lock (_lock) return _lastOutput; } }
    public bool IsAsking { get { lock (_lock) return _asking is not null; } }

    public async Task<bool> IsReadyAsync()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            using var response = await _http.GetAsync("/api/skills", limit.Token);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { return false; }
    }

    /// <summary>Says why a server given with --url cannot be used.</summary>
    public async Task CheckAsync()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            using var response = await _http.GetAsync("/api/skills", limit.Token);
            if (response.IsSuccessStatusCode) return;
            throw new StartException(response.StatusCode == System.Net.HttpStatusCode.Unauthorized
                ? $"{Url} wants a key: set CSAGENT_API_KEY"
                : $"{Url} answered {(int)response.StatusCode}: is it csagent --api?");
        }
        catch (HttpRequestException ex) { throw new StartException($"cannot connect to {Url}: {ex.Message}"); }
        catch (OperationCanceledException) { throw new StartException($"{Url} does not answer"); }
    }

    /// <summary>Starts a turn. False when one is already running: the server holds one conversation.</summary>
    public bool Submit(string prompt, PastedImage? image = null)
    {
        if (string.IsNullOrWhiteSpace(prompt)) return false;
        lock (_lock)
        {
            if (_run is not null) return false;
            var run = _run = new CancellationTokenSource();
            _current = Task.Run(() => RunAsync(prompt, image, run));
        }
        return true;
    }

    public void Stop()
    {
        lock (_lock) _run?.Cancel();
    }

    public async Task CloseAsync()
    {
        Stop();
        try { await _current.WaitAsync(TimeSpan.FromSeconds(5)); }
        catch (TimeoutException) { }
    }

    /// <summary>Answers the pending question. Nothing happens when there is none.</summary>
    public void Answer(bool allow)
    {
        string? tool;
        FileChange? change;
        lock (_lock) { (tool, change) = (_asking, _change); _asking = null; _change = null; }
        if (tool is null) return;
        // Another tab, or the user, may have changed the file since: what is allowed must be what was shown.
        if (allow && change is not null && (FileChange.Preview(tool, _lastCall.Args) is not { } now || !now.SameAs(change)))
        {
            now = FileChange.Preview(tool, _lastCall.Args) ?? change;
            now = now with { Notes = ["The file changed while this was waiting. This is the change as it is now.", .. now.Notes] };
            lock (_lock) (_asking, _change) = (tool, now);
            View?.SetQuestion($"Allow {Theme.Verb(tool)}?", now);
            return;
        }
        View?.SetQuestion(null);
        if (change is not null) View?.AddChange(change, ShownLines, allow);
        _ = Task.Run(async () =>
        {
            try
            {
                using var response = await _http.PostAsync("/api/confirm", new StringContent(allow ? "true" : "false"));
                if (response.IsSuccessStatusCode)
                {
                    if (change is null && !allow) Add(EntryKind.Detail, $"Declined: {Theme.Verb(tool)}");
                }
                else Add(EntryKind.Error, $"CSAgent did not take the answer ({(int)response.StatusCode}).");
            }
            catch (HttpRequestException ex) { Add(EntryKind.Error, $"The answer was not sent: {ex.Message}"); }
        });
    }

    private async Task RunAsync(string prompt, PastedImage? image, CancellationTokenSource run)
    {
        try
        {
            Add(EntryKind.User, prompt);
            if (image is not null) Add(EntryKind.Detail, $"  + image {image.Size}");
            View?.SetStatus("Working");
            _clock.Restart();
            WentWell = true;
            using var form = new MultipartFormDataContent { { new StringContent(prompt), "prompt" } };
            if (image is not null)
            {
                // CSAgent then takes its vision model for this message, by itself.
                var picture = new ByteArrayContent(image.Png);
                picture.Headers.ContentType = new MediaTypeHeaderValue("image/png");
                form.Add(picture, "image", "clipboard.png");
            }
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/chat") { Content = form };
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, run.Token);
            if (!response.IsSuccessStatusCode)
            {
                WentWell = false;
                Add(EntryKind.Error, $"CSAgent answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(run.Token)}");
                return;
            }
            // "done" is not always the last event: read until the server closes the stream.
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(run.Token), Encoding.UTF8);
            while (await reader.ReadLineAsync(run.Token) is { } line)
                if (line.StartsWith("data:", StringComparison.Ordinal)) Handle(line[5..]);
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested) { WentWell = false; Add(EntryKind.Warning, "Stopped."); }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            WentWell = false;
            Add(EntryKind.Error, $"Connection to CSAgent lost: {ex.Message}");
        }
        finally
        {
            lock (_lock) { _run = null; _asking = null; _change = null; }
            _callPending = false;
            run.Dispose();
            View?.SetQuestion(null);
            View?.SetStatus("");
        }
    }

    /// <summary>One event: <c>{"id": 1, "type": "thought", "data": ...}</c>. Types this version does not know are ignored.</summary>
    private void Handle(string json)
    {
        JsonNode? message;
        try { message = JsonNode.Parse(json); }
        catch (JsonException) { return; }
        var data = message?["data"];

        var type = Text(message?["type"]);
        if (type != "confirm") ShowCall();

        switch (type)
        {
            case "step": View?.SetStatus($"Working · step {data?["n"]}/{data?["m"]}"); break;
            case "thought": if (Text(data).Trim().Length > 0) Add(EntryKind.Assistant, Text(data)); break;
            case "model": View?.SetModel(Text(data)); break;
            case "call":
                _lastCall = (Text(data?["n"]), Text(data?["a"]));
                // A file tool is shown as a diff, but only if a confirmation follows: without one, the file
                // may already have changed. The next event tells.
                _callPending = true;
                if (!_sameFolder || !FileChange.Handles(_lastCall.Name)) ShowCall();
                break;
            case "result":
                var output = Text(data?["r"]);
                var failed = data?["e"]?.GetValueKind() == JsonValueKind.True;
                lock (_lock) _lastOutput = FileChange.View($"{Theme.Verb(_lastCall.Name)} · output", output);
                // After a change the user has just seen, "OK" adds nothing.
                if (!failed && FileChange.Handles(_lastCall.Name) && output.StartsWith("OK", StringComparison.Ordinal)) break;
                if (output == "Tool call declined by user.") break;
                Add(failed ? EntryKind.Failed : EntryKind.Output, Shorten(output, failed ? ShownLines : ShownOutput));
                break;
            case "confirm": Ask(Text(data?["tool"])); break;
            case "done":
                Add(EntryKind.Success, $"Done in {(int)_clock.Elapsed.TotalSeconds}s");
                View?.SetStatus("Saving");   // its summary is written after the answer
                break;
            case "error": WentWell = false; Add(EntryKind.Error, Text(data)); break;
            case "warning":
                // CSAgent's notes on its own housekeeping are not warnings, and "unchanged" says nothing.
                var note = Text(data);
                if (note.StartsWith("Session summary unchanged", StringComparison.Ordinal)) break;
                Add(note.StartsWith("Session ", StringComparison.Ordinal) ? EntryKind.Detail : EntryKind.Warning, note);
                break;
            case "danger": Add(EntryKind.Danger, Text(data)); break;
        }
    }

    private void ShowCall()
    {
        if (!_callPending) return;
        _callPending = false;
        Add(EntryKind.Call, $"{Theme.Verb(_lastCall.Name)} {OneLine(_lastCall.Args) ?? Shorten(_lastCall.Args, ShownLines)}");
    }

    private void Ask(string tool)
    {
        if (_callPending && _lastCall.Name == tool && FileChange.Preview(tool, _lastCall.Args) is { } change)
        {
            _callPending = false;
            lock (_lock) (_asking, _change) = (tool, change);
            View?.SetQuestion($"Allow {Theme.Verb(tool)}?", change);
            return;
        }
        ShowCall();
        // Nothing is allowed unseen: a call that was shortened is shown whole first.
        var (name, arguments) = _lastCall;
        if (name == tool && OneLine(arguments) is null && Shorten(arguments, ShownLines) != arguments.TrimEnd()) Add(EntryKind.Call, $"{Theme.Verb(name)} {arguments}");
        lock (_lock) _asking = tool;
        View?.SetQuestion($"Allow {Theme.Verb(tool)}?");
    }

    private void Add(EntryKind kind, string text) => View?.Add(kind, text);

    private static string Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : "";

    /// <summary>Simple arguments on one line, whole, or null when they need their JSON: <c>app.cs</c>, <c>pattern="x" path="src"</c>.</summary>
    private static string? OneLine(string arguments)
    {
        try
        {
            if (JsonNode.Parse(arguments) is not JsonObject args) return null;
            var parts = new List<string>();
            foreach (var (name, value) in args)
            {
                if (value is not JsonValue) return null;
                var text = value.ToString();
                if (text.Length > 100 || text.Contains('\n')) return null;
                parts.Add(args.Count == 1 ? text : value.GetValueKind() == JsonValueKind.String ? $"{name}=\"{text}\"" : $"{name}={text}");
            }
            var line = string.Join(" ", parts);
            return line.Length <= 200 ? line : null;
        }
        catch (JsonException) { return null; }
    }

    private static string Shorten(string text, int shown)
    {
        var lines = text.TrimEnd().Split('\n');
        return lines.Length <= shown + 1   // "1 more line" would take its place
            ? text.TrimEnd()
            : string.Join('\n', lines.Take(shown)) + $"\n… {lines.Length - shown} more lines";
    }

    public void Dispose() => _http.Dispose();
}
