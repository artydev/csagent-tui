using R3;
using System.Diagnostics;
using Termina.Components.Streaming;
using Termina.Layout;
using Termina.Rendering;
using Termina.Terminal;

namespace CsAgentTui;

/// <summary>What a tab needs from the page it is on.</summary>
public interface ITabHost
{
    UiOptions Options { get; }
    /// <summary>Runs on the thread of the screen.</summary>
    void Post(Action action);
    /// <summary>Something of the tab changed: its state, or with <paramref name="layout"/> what takes the place of its transcript.</summary>
    void Changed(ChatTab tab, bool layout = false);
    void Send(ChatTab tab, string text);
    /// <summary>The agent has finished its turn.</summary>
    void Finished(ChatTab tab);
    /// <summary>The agent waits for a yes or a no.</summary>
    void Asking(ChatTab tab);
}

public enum TabState { Idle, Working, Asking, Finished }

/// <summary>One agent on the screen: its session, its transcript, the message being written, and what it waits for.</summary>
public sealed class ChatTab : IChatView
{
    private const string Spinner = "⠋⠙⠹⠸⠼⠴⠦⠧⠇⠏";

    private readonly ITabHost _host;
    private readonly StreamingTextNode _transcript;
    private readonly PanelNode _box;
    private readonly IDisposable _submitted;
    private readonly Stopwatch _busy = new();
    private Timer? _ticker;
    private string _status = "";

    public SessionManager Sessions { get; }
    public ChatClient Client => Sessions.Client;
    public TextAreaNode Input { get; }
    public IScrollable Transcript => _transcript;

    public DiffView? Diff { get; private set; }         // in the place of the transcript: a change that waits for an answer, or a tool output
    public bool IsViewing { get; private set; }         // a tool output, opened with Ctrl+O
    public SessionView? Picker { get; private set; }
    public string? Deleting { get; set; }               // the session whose deletion is being confirmed
    public string? Opening { get; private set; }        // the session being opened
    public bool IsOpening => Opening is not null;
    public string? Question { get; private set; }
    public string Model { get; private set; } = "";
    /// <summary>The end of a request that the user has not seen: the tab was not the one on screen.</summary>
    public bool Unseen { get; set; }

    /// <summary>Goes with the next message.</summary>
    public PastedImage? Image { get; set; }

    /// <summary>Sent while the agent was working: they go one by one, each when the turn before is over.</summary>
    public List<(string Text, PastedImage? Image)> Waiting { get; } = [];

    /// <summary>The last text of the agent, as it wrote it.</summary>
    public string? LastAnswer { get; private set; }

    private FileChange? _shown;

    public ChatTab(SessionManager sessions, ITabHost host)
    {
        (Sessions, _host) = (sessions, host);
        _transcript = StreamingTextNode.Create().WithPrefix("  ").WithForeground(Theme.Text)
            .WithScrollbar(new ScrollbarOptions { TrackChar = ' ', ThumbChar = '┃', ThumbColor = Theme.Muted });
        Input = new TextAreaNode().WithPlaceholder("Describe a task or ask a question").WithMaxHeight(8).WithForeground(Theme.Text);
        // The title is a piece of border: without one, Termina 0.17.1 leaves a gap in its place.
        _box = new PanelNode().WithTitle("─").WithBorder(BorderStyle.Rounded).WithContent(Layouts.Horizontal()
            .WithChild(new TextNode("❯ ").WithForeground(Theme.Prompt).Width(2))
            .WithChild(Input));
        _submitted = Input.Submitted.Subscribe(text => { if (_taking) _taken = text; else _host.Send(this, text); });
        Client.View = this;
    }

    private bool _taking;
    private string _taken = "";

    /// <summary>
    /// Empties the message box and gives what was in it. A long paste only shows as "[Pasted 12 lines]" in its Text: the
    /// whole of it comes out when the message is submitted, so this does that, without sending it.
    /// </summary>
    public string TakeDraft()
    {
        (_taking, _taken) = (true, "");
        try { Input.HandleInput(new ConsoleKeyInfo('\r', ConsoleKey.Enter, false, false, false)); }
        finally { _taking = false; }
        Input.Clear();
        return _taken;
    }

    public string Name => Sessions.Current ?? (Sessions.CanSwitch ? "new" : Client.Url.Authority);

    public TabState State => Question is not null ? TabState.Asking : _status.Length > 0 || Client.IsBusy ? TabState.Working : Unseen ? TabState.Finished : TabState.Idle;

    public char SpinnerNow => Spinner[(int)(_busy.ElapsedMilliseconds / 100 % Spinner.Length)];

    public ILayoutNode Box
    {
        get
        {
            _box.WithBorderColor(Question is not null ? Theme.Attention : _status.Length > 0 ? Theme.Working : IsViewing || Picker is not null ? Theme.Muted : Theme.Accent);
            List<string> title = [];
            if (Waiting.Count > 0)
            {
                var next = Markdown.Clean(Waiting[0].Text).Replace('\n', ' ').Trim();
                title.Add($"{(Waiting.Count == 1 ? "" : Waiting.Count + " ")}waiting: {(next.Length > 40 ? next[..40] + "…" : next)}");
            }
            if (Image is not null) title.Add($"+ image {Image.Size}" + (Client.IsBusy ? "" : " · Esc to remove"));
            _box.WithTitle(title.Count == 0 ? "─" : $" {string.Join(" · ", title)} ");
            return _box.HeightAuto(3, 10);
        }
    }

    public ILayoutNode Main
    {
        get
        {
            if (Picker is not null) return Frame(" Sessions ", Theme.Accent, Picker);
            return _shown is null || Diff is null
                ? _transcript.Fill()
                : Frame($" {Markdown.Clean(_shown.Summary).Replace('\n', ' ')} ", IsViewing ? Theme.Muted : Theme.Attention, Diff);

            static ILayoutNode Frame(string title, Color color, ILayoutNode content) =>
                new PanelNode().WithTitle(title).WithTitleColor(color).WithBorder(BorderStyle.Rounded).WithBorderColor(color).WithContent(content).Fill();
        }
    }

    public string Footer =>
        Question is not null
            ? $"{Question}   Ctrl+Y yes   Ctrl+N no"
            : _status.Length > 0
                ? $"{SpinnerNow} {_status} · {(int)_busy.Elapsed.TotalSeconds}s{(IsOpening ? "" : "   Esc to stop")}"
                : Deleting is not null ? $"Delete '{Deleting}' for good?   Ctrl+Y yes   Ctrl+N no"
                : Picker is not null ? "Enter open   Ctrl+D delete   Esc close"
                : IsViewing ? "Esc to close"
                : Sessions.CanSwitch && Sessions.Current is null ? "Ctrl+S to choose a session" : "Enter to send   Shift+Enter new line";

    public Color FooterColor =>
        Question is not null || Deleting is not null ? Theme.Attention : _status.Length > 0 ? Theme.Working : Theme.Muted;

    private void Redraw() => _host.Changed(this);

    // ── What takes the place of the transcript ──────────────────────────────

    /// <summary>Opens a change or a tool output in the place of the transcript, or closes it.</summary>
    private void Cover(FileChange? change, bool viewing)
    {
        (_shown, IsViewing, Picker, Deleting) = (change, viewing && change is not null, null, null);
        Diff = change is null ? null : new DiffView(change, Redraw);
        _host.Changed(this, layout: true);
    }

    public void Look(FileChange? output) => Cover(output, viewing: true);

    public void Pick(Func<string, bool> isOpen)
    {
        Cover(null, false);
        Picker = new SessionView(isOpen, Redraw);
        _host.Changed(this, layout: true);
    }

    public void ClosePicker() => Cover(null, false);

    public void Open(string name)
    {
        Opening = name;
        IChatView view = this;
        view.SetStatus($"Opening {name}");
        _ = Task.Run(async () =>
        {
            string? error = null;
            try { await Sessions.OpenAsync(name); }
            catch (StartException ex) { error = ex.Message; }
            _host.Post(() =>
            {
                Opening = null;
                if (error is null) { Model = ""; ShowSession(); }
                else Show(EntryKind.Error, $"'{name}' was not opened: {error}");
            });
            view.SetStatus("");
        });
    }

    public bool ScrollTranscript(ConsoleKeyInfo key) =>
        _transcript.HandleInput(key, Math.Max(4, Console.WindowHeight - 6 - TitleBar.Rows), Math.Max(20, Console.WindowWidth - 1));

    /// <summary>Empties the transcript. The conversation itself, which CSAgent keeps, does not change.</summary>
    public void ClearTranscript()
    {
        _transcript.Clear();
        _transcript.AppendLine("");
        _transcript.ScrollToBottom();
    }

    public void ScrollToEnd() => _transcript.ScrollToBottom();

    /// <summary>The start of the transcript: where we are, then the end of the conversation, or the keys when there is none.</summary>
    public void ShowSession()
    {
        LastAnswer = null;
        _transcript.Clear();
        _transcript.AppendLine("");
        var mcp = Sessions.McpFile is { } file ? $"MCP servers: {Markdown.Clean(Path.GetFileName(file))}" : null;
        var past = Sessions.Current is { } name ? CsAgentTui.Sessions.Of(name) : [];
        if (past.Count > 0)
        {
            // A resumed session: its last messages say more than the keys.
            var shown = past.Skip(Math.Max(0, past.Count - 4)).ToList();
            if (past.Count > shown.Count) _transcript.AppendLine($"{past.Count - shown.Count} earlier messages", Theme.Muted);
            foreach (var message in shown) Show(message.FromUser ? EntryKind.User : EntryKind.Assistant, message.Text);
            _transcript.AppendLine("");
            _transcript.AppendLine("Session resumed" + (mcp is null ? "" : $" · {mcp}"), Theme.Muted);
            _transcript.ScrollToBottom();
            return;
        }
        if (mcp is not null) { _transcript.AppendLine(mcp, Theme.Muted); _transcript.AppendLine(""); }
        var history = _host.Options.Mouse ? "↑ ↓" : "Ctrl+↑ ↓";
        foreach (var (key, use) in ((string, string)[])[
            ("Enter", "send"), ("Shift+Enter", "new line"), (history, "history (type first to search)"),
            (_host.Options.Mouse ? "PgUp PgDn" : "↑ ↓ PgUp PgDn", "scroll"), ("Ctrl+O", "full output of the last tool"),
            ("Ctrl+K", "copy the last answer"), ("Ctrl+L", "clear the screen"), ("Ctrl+S", "sessions"), ("Ctrl+T", "new tab, for another agent; F1 F2… to switch, Ctrl+W to close"), ("Mouse", _host.Options.Mouse ? "drag to copy, right-click to paste" : "left to the terminal"), ("Ctrl+P", "attach the image in the clipboard"), ("Esc", "stop or clear"), ("exit", "quit")])
        {
            _transcript.Append($"{key,-14}", Theme.Code);
            _transcript.AppendLine(use, Theme.Muted);
        }
    }

    // ── IChatView: called from the client's thread ───────────────────────────

    void IChatView.SetModel(string name) => _host.Post(() => { Model = name; Redraw(); });

    void IChatView.SetStatus(string text) => _host.Post(() =>
    {
        var finished = text.Length == 0 && _status.Length > 0 && !IsOpening;
        if (text.Length == 0)
        {
            _ticker?.Dispose();
            _ticker = null;
            if (finished) Unseen = true;   // the page clears it when the tab is on screen
        }
        else if (_ticker is null)
        {
            _busy.Restart();
            _ticker = new Timer(_ => _host.Post(() => { if (_status.Length > 0) Redraw(); }), null, 100, 100);
        }
        _status = text;
        if (finished) _host.Finished(this);   // first: it may start the next turn
        Redraw();
    });

    void IChatView.SetQuestion(string? question, FileChange? change) => _host.Post(() =>
    {
        // The end of a turn clears a question that may not be there: an output being read stays open.
        if (question is null && Question is null) return;
        Question = question;
        Cover(change, viewing: false);
        if (question is not null) _host.Asking(this);
    });

    void IChatView.AddChange(FileChange change, int lines, bool allowed) => _host.Post(() =>
    {
        _transcript.AppendLine("");
        _transcript.Append(allowed ? "● " : "○ ", allowed ? Theme.Good : Theme.Muted);
        _transcript.Append(Markdown.Clean(change.Title), Theme.Text, null, TextDecoration.Bold);
        if (change.Added > 0) _transcript.Append($"  +{change.Added}", Theme.Good);
        if (change.Removed > 0) _transcript.Append($"  −{change.Removed}", Theme.Bad);
        _transcript.AppendLine(allowed ? "" : "  declined", Theme.Muted);
        foreach (var note in change.Notes) _transcript.AppendLine("  " + note, Theme.Muted);
        if (!allowed) return;
        var digits = change.Lines.Count == 0 ? 1 : change.Lines.Max(l => l.Number).ToString().Length;
        foreach (var line in change.Lines.Take(lines))
        {
            var (mark, color) = DiffView.Style(line.Kind);
            if (line.Kind == DiffKind.Gap) { _transcript.AppendLine($"  ··· {line.Text}", color); continue; }
            _transcript.Append($"  {line.Number.ToString().PadLeft(digits)} ", Theme.Muted);
            _transcript.AppendLine($"{mark} {line.Text}", color);
        }
        if (change.Lines.Count > lines) _transcript.AppendLine($"  … {change.Lines.Count - lines} more lines", Theme.Muted);
    });

    void IChatView.Add(EntryKind kind, string text) => _host.Post(() => Show(kind, text));

    public void Show(EntryKind kind, string text)
    {
        text = Markdown.Clean(text).TrimEnd();
        switch (kind)
        {
            case EntryKind.Assistant:
                LastAnswer = text;
                _transcript.AppendLine("");
                foreach (var segment in Markdown.Render(text, Math.Max(20, Console.WindowWidth - 4))) _transcript.Append(segment);
                break;
            case EntryKind.User:
                _transcript.AppendLine("");
                _transcript.Append("❯ ", Theme.Prompt);
                _transcript.AppendLine(text.Replace("\n", "\n  "), Theme.Text, null, TextDecoration.Bold);
                break;
            case EntryKind.Call:
                // The verb is one word, or two for "Git status" and "Web search".
                var name = text.IndexOf(' ', text.StartsWith("Git ", StringComparison.Ordinal) || text.StartsWith("Web ", StringComparison.Ordinal) ? 4 : 0);
                if (name < 0) name = text.Length;
                _transcript.AppendLine("");
                _transcript.Append("● ", Theme.Of(text[..name]));
                _transcript.Append(text[..name], Theme.Of(text[..name]), null, TextDecoration.Bold);
                _transcript.AppendLine(text[name..].Replace("\n", "\n  "), Theme.Muted);
                break;
            case EntryKind.Output: _transcript.AppendLine("  └ " + text.Replace("\n", "\n    "), Theme.Muted); break;
            case EntryKind.Failed: _transcript.AppendLine("  └ " + text.Replace("\n", "\n    "), Theme.Bad); break;
            case EntryKind.Error or EntryKind.Danger: Line("✗ ", Theme.Bad); break;
            case EntryKind.Warning: Line("! ", Theme.Attention); break;
            case EntryKind.Success: _transcript.AppendLine(""); _transcript.Append("✓ ", Theme.Good); _transcript.AppendLine(text, Theme.Muted); break;
            default: Line("", Theme.Muted); break;
        }

        void Line(string mark, Color color) =>
            _transcript.AppendLine(mark + text.Replace("\n", "\n" + new string(' ', mark.Length)), color);
    }

    /// <param name="nodes">False when the page disposes of what it shows by itself: a node must not be disposed twice.</param>
    public void Dispose(bool nodes)
    {
        _ticker?.Dispose();
        _ticker = null;
        _submitted.Dispose();
        if (!nodes) return;
        _transcript.Dispose();
        _box.Dispose();
    }
}
