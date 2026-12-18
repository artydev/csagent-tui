using R3;
using Termina.Extensions;
using Termina.Input;
using Termina.Layout;
using Termina.Reactive;
using Termina.Rendering;
using Termina.Terminal;

namespace CsAgentTui;

/// <param name="Mouse">Whether the mouse is ours: else the terminal sends the wheel as the arrows.</param>
public sealed record UiOptions(bool Mouse);

public sealed class ChatViewModel(Workspace work, PromptHistory history, UiOptions options, SystemClipboard clipboard, MouseInput mouse, DiffingTerminal screen, Attention attention, WindowTitle title) : ReactiveViewModel
{
    public SystemClipboard Clipboard { get; } = clipboard;
    public MouseInput Mouse { get; } = mouse;
    public DiffingTerminal Screen { get; } = screen;
    public Attention Attention { get; } = attention;
    public WindowTitle Title { get; } = title;
    public Workspace Work { get; } = work;
    public PromptHistory History { get; } = history;
    public UiOptions Options { get; } = options;
    public ReactiveProperty<string> Footer { get; } = new("");
    public ReactiveProperty<(string Session, string Model)> Context { get; } = new(("", ""));

    public override void Dispose()
    {
        Footer.Dispose();
        Context.Dispose();
        base.Dispose();
    }
}

/// <summary>The screen: the title, the tabs when there are several, then the transcript, the message box and the status line of the active one.</summary>
public sealed class ChatPage : ReactivePage<ChatViewModel>, ITabHost
{
    /// <summary>Asks the terminal for the moves of the mouse while a button is down, besides the clicks Termina asks for.</summary>
    private const string DragsOn = "\x1b[?1002h";
    public const string DragsOff = "\x1b[?1002l";

    private const int MaxTabs = 9;

    private readonly List<ChatTab> _tabs = [];
    private int _active;
    private bool _quitAsked;      // "exit" was typed once while other tabs were working
    private DateTime _interrupted; // the last Ctrl+C

    private readonly Selection _selection = new();
    private TabBar? _bar;
    private string? _notice;      // a word in the status line, for a moment
    private Timer? _noticeEnd;
    private Timer? _resizeEnd;
    private Timer? _sizeWatch;
    private (int Width, int Height) _size;

    private ChatTab Tab => _tabs[_active];
    private ChatTab? _done;   // has just finished, and no key was pressed since
    private PromptHistory History => ViewModel.History;

    protected override void OnBound()
    {
        ViewModel.Input.OfType<IInputEvent, KeyPressed>().Subscribe(pressed => OnKey(pressed.KeyInfo)).DisposeWith(Subscriptions);
        // The wheel over the transcript is taken by Termina; this is the rest of the screen, and the diff.
        ViewModel.Input.OfType<IInputEvent, MouseScrollEvent>().Subscribe(wheel =>
        {
            var up = wheel.Delta > 0;
            Seen();
            _selection.Clear();
            if (Tab.Picker is not null) Tab.Picker.Move(up ? -1 : 1);
            else if (Tab.Diff is not null) Tab.Diff.ScrollBy(up ? -3 : 3);
            else if (up) Tab.Transcript.ScrollUp(3);
            else Tab.Transcript.ScrollDown(3);
        }).DisposeWith(Subscriptions);

        ViewModel.Input.OfType<IInputEvent, ResizeEvent>().Subscribe(_ => OnResize()).DisposeWith(Subscriptions);
        // On Windows, Termina 0.17.1 may only see a new size at the next key: what the resize puts in the input wakes it
        // up, and it then waits for a key. So the size is watched here as well.
        _size = WindowSize();
        _sizeWatch = new Timer(_ =>
        {
            var size = WindowSize();
            if (size == _size) return;
            _size = size;
            Post(OnResize);
        }, null, 100, 100);
        ViewModel.Input.OfType<IInputEvent, PasteEvent>().Subscribe(paste => Tab.Input.HandlePaste(paste)).DisposeWith(Subscriptions);
        if (ViewModel.Options.Mouse)
        {
            ViewModel.Mouse.Pointed += OnPointer;
            Post(() => Console.Out.Write(DragsOn));   // once the screen is set up: it replaces what Termina asked for
        }

        var first = new ChatTab(ViewModel.Work.First, this);
        _tabs.Add(first);
        first.ShowSession();
        Changed(first);
    }

    public override void Dispose()
    {
        ViewModel.Mouse.Pointed -= OnPointer;
        _noticeEnd?.Dispose();
        _sizeWatch?.Dispose();
        _resizeEnd?.Dispose();
        // The layout on screen disposes of its own nodes, and they are those of the active tab.
        foreach (var tab in _tabs) tab.Dispose(nodes: tab != Tab);
        base.Dispose();
    }

    /// <summary>
    /// Termina draws once for a new size, with the layout of the old one, then only what changes. But a terminal moves
    /// and cuts what it shows while its window is dragged, also after that: the whole screen is drawn again now, and
    /// twice more once the size has settled.
    /// </summary>
    private void OnResize()
    {
        _selection.Clear();   // its rows and columns are no longer those of the text
        Post(Redraw);
        _resizeEnd?.Dispose();
        var left = 2;
        _resizeEnd = new Timer(_ => { if (Interlocked.Decrement(ref left) >= 0) Post(Redraw); }, null, 200, 600);
    }

    private (int Width, int Height) WindowSize()
    {
        try { return (Console.WindowWidth, Console.WindowHeight); }
        catch (IOException) { return _size; }
    }

    private void Redraw()
    {
        ViewModel.Screen.ForceFullRefresh();
        ViewModel.RequestRedraw();
    }

    // Built again when the tab changes, or what is in the place of its transcript.
    public override ILayoutNode BuildLayout()
    {
        var screen = Layouts.Vertical().WithChild(new TitleBar(Directory.GetCurrentDirectory()));
        _bar = _tabs.Count > 1 ? new TabBar(_tabs, () => _active) : null;
        if (_bar is not null) screen = screen.WithChild(_bar);
        screen = screen
            .WithChild(Tab.Main)
            .WithChild(Tab.Box)
            .WithChild(Layouts.Horizontal()
                .WithChild(ViewModel.Footer.Select<string, ILayoutNode>(text => new TextNode("  " + text).NoWrap().WithForeground(_notice is not null ? Theme.Good : Tab.FooterColor)).AsLayout().WidthFill(3))
                .WithChild(ViewModel.Context.Select<(string Session, string Model), ILayoutNode>(at => new ContextView(at.Session, at.Model)).AsLayout().WidthFill(2))
                .Height(1));
        ILayoutNode whole = Theme.Background is { } background
            ? new PanelNode().WithBorder(BorderStyle.None).WithBackground(background).WithContent(screen).Fill()
            : screen;
        return new SelectionLayer(whole, _selection);
    }

    // ── Tabs ────────────────────────────────────────────────────────────────

    UiOptions ITabHost.Options => ViewModel.Options;
    void ITabHost.Post(Action action) => Post(action);

    public void Changed(ChatTab tab, bool layout = false)
    {
        if (!_tabs.Contains(tab)) return;   // closed since
        if (tab == Tab)
        {
            tab.Unseen = false;
            if (layout) { _selection.Clear(); InvalidateLayout(); }
            _ = tab.Box;                    // its colour follows the state
            ViewModel.Footer.Value = _notice ?? tab.Footer;
            ViewModel.Context.Value = (tab.Sessions.Current ?? "", tab.Model);
        }
        ShowTitle();
        ViewModel.RequestRedraw();
    }

    private void Activate(int index)
    {
        if (index < 0 || index >= _tabs.Count) return;
        _active = index;
        _quitAsked = false;
        History.Reset();
        Changed(Tab, layout: true);
    }

    private ChatTab? WhereIsOpen(string session) => _tabs.FirstOrDefault(t => string.Equals(t.Sessions.Current, session, StringComparison.OrdinalIgnoreCase));

    private void NewTab()
    {
        if (!Tab.Sessions.CanSwitch) { Tab.Show(EntryKind.Detail, "A server given with --url holds one conversation: no tabs here."); return; }
        if (_tabs.Count >= MaxTabs) { Tab.Show(EntryKind.Detail, $"{MaxTabs} tabs at most."); return; }
        var tab = new ChatTab(ViewModel.Work.Add(), this);
        _tabs.Add(tab);
        Activate(_tabs.Count - 1);
        tab.Pick(name => WhereIsOpen(name) is not null);
    }

    private void CloseTab()
    {
        var tab = Tab;
        if (_tabs.Count == 1) { tab.Show(EntryKind.Detail, "This is the only tab: type exit to quit."); return; }
        if (tab.Client.IsBusy || tab.IsOpening) { tab.Show(EntryKind.Detail, "Stop the request first, with Esc."); return; }
        _tabs.RemoveAt(_active);
        Activate(Math.Min(_active, _tabs.Count - 1));   // the closed one leaves the screen before it is disposed
        ViewModel.Work.Close(tab.Sessions);
        tab.Dispose(nodes: true);
    }

    /// <summary>F1 to F9. (Alt and a digit would reach us as Esc, then the digit.)</summary>
    private static int TabOf(ConsoleKeyInfo key) =>
        key.Modifiers == 0 && key.Key is >= ConsoleKey.F1 and <= ConsoleKey.F9 ? key.Key - ConsoleKey.F1 : -1;

    // ── Mouse ───────────────────────────────────────────────────────────────

    // Called on the input thread, in order.
    /// <summary>The user is here.</summary>
    private void Seen()
    {
        ViewModel.Attention.Seen();
        if (_done is null) return;
        _done = null;
        ShowTitle();
    }

    private void ShowTitle() => ViewModel.Title.Show(_tabs, Tab, _done is { } done && _tabs.Contains(done) ? done : null);

    private void OnPointer(Pointer pointer) => Post(() =>
    {
        Seen();
        switch (pointer.Kind)
        {
            case PointerKind.Press:
                if (_bar is not null && pointer.Y == TitleBar.Rows) { Activate(_bar.At(pointer.X)); return; }
                _selection.Press(pointer.X, pointer.Y, TitleBar.Rows + (_bar is null ? 0 : 1));   // under the title, and the tabs
                break;
            case PointerKind.Drag: _selection.Drag(pointer.X, pointer.Y); break;
            case PointerKind.Release when _selection.Release() is { Length: > 0 } text: Copy(text); break;
            case PointerKind.RightPress:
                if (Tab.Picker is null) Paste();
                break;
        }
        ViewModel.RequestRedraw();
    });

    /// <summary>The text of the clipboard, or else its picture.</summary>
    private void Paste()
    {
        if (ViewModel.Clipboard.Read() is not { Length: > 0 } text) { Attach(); return; }
        History.Reset();
        Tab.Input.HandlePaste(new PasteEvent(text));
    }

    private void Attach()
    {
        var tab = Tab;
        _ = Task.Run(() =>
        {
            var image = ViewModel.Clipboard.ReadImage();
            Post(() =>
            {
                if (image is null) Notice("No image in the clipboard");
                else if (image.Png.Length > PastedImage.MaxBytes) Notice($"This image is too big ({image.Size}): {PastedImage.MaxBytes / 1048576} MB at most");
                else { tab.Image = image; Changed(tab); }
            });
        });
    }

    private void Copy(string text, string done = "Copied")
    {
        var lines = text.Count(c => c == '\n') + 1;
        Notice(ViewModel.Clipboard.Copy(text) ? lines == 1 ? done : $"{done}, {lines} lines" : "The clipboard is not available");
    }

    private void Notice(string text)
    {
        _notice = text;
        _noticeEnd?.Dispose();
        _noticeEnd = new Timer(_ => Post(() => { _notice = null; Changed(Tab); }), null, 1800, Timeout.Infinite);
        Changed(Tab);
    }

    // ── Messages and keys ───────────────────────────────────────────────────

    public void Send(ChatTab tab, string text)
    {
        if (text.Trim().Equals("exit", StringComparison.OrdinalIgnoreCase))
        {
            var working = _tabs.Count(t => t != tab && t.Client.IsBusy);
            if (working == 0 || _quitAsked) { Shutdown(); return; }
            _quitAsked = true;
            tab.Input.Clear();
            tab.Show(EntryKind.Warning, $"{working} other {(working == 1 ? "tab is" : "tabs are")} still working. Type exit again to stop and quit.");
            return;
        }
        _quitAsked = false;
        if (tab.Sessions.CanSwitch && tab.Sessions.Current is null) return;   // no session chosen yet
        if (string.IsNullOrWhiteSpace(text)) return;
        // After those that wait already, if any.
        if (tab.Waiting.Count > 0 || !tab.Client.Submit(text, tab.Image)) tab.Waiting.Add((text, tab.Image));
        tab.Image = null;
        History.Add(text);
        tab.Input.Clear();
        Changed(tab);
        tab.ScrollToEnd();
    }

    public void Finished(ChatTab tab)
    {
        if (tab.Waiting.Count > 0)
        {
            var (text, image) = tab.Waiting[0];
            if (tab.Client.WentWell && tab.Client.Submit(text, image))
            {
                tab.Waiting.RemoveAt(0);
                tab.Unseen = false;
                Changed(tab);
                return;
            }
            // Busy again already: its turn comes after this one.
            if (tab.Client.IsBusy) return;
            TakeBack(tab);
        }
        _done = tab;
        ShowTitle();
        ViewModel.Attention.Call();
    }

    public void Asking(ChatTab tab) => ViewModel.Attention.Call();

    /// <summary>After a stop or an error, what was waiting may no longer make sense: it goes back to the message box.</summary>
    private void TakeBack(ChatTab tab)
    {
        var draft = tab.TakeDraft();
        tab.Image ??= tab.Waiting.Select(w => w.Image).FirstOrDefault(i => i is not null);
        Write(tab.Input, string.Join("\n", tab.Waiting.Select(w => w.Text).Append(draft).Where(t => t.Length > 0)));
        tab.Waiting.Clear();
        Changed(tab);
    }

    private void OnKey(ConsoleKeyInfo key)
    {
        Seen();
        var (tab, client, input) = (Tab, Tab.Client, Tab.Input);
        var ctrl = key.Modifiers.HasFlag(ConsoleModifiers.Control);

        if (ctrl && key.Key == ConsoleKey.C)
        {
            if (_selection.IsActive) { Copy(_selection.Text()); return; }
            if (DateTime.UtcNow - _interrupted < TimeSpan.FromSeconds(2)) { Shutdown(); return; }
            _interrupted = DateTime.UtcNow;
            Notice("Ctrl+C again to quit");
            return;
        }
        if (_selection.Clear()) ViewModel.RequestRedraw();

        // Moving between tabs is always possible, also when one of them asks something.
        if (ctrl && key.Key is (ConsoleKey.PageUp or ConsoleKey.PageDown))
        {
            Activate((_active + (key.Key == ConsoleKey.PageDown ? 1 : _tabs.Count - 1)) % _tabs.Count);
            return;
        }
        if (TabOf(key) is >= 0 and var wanted) { Activate(wanted); return; }
        if (ctrl && key.Key == ConsoleKey.L)
        {
            // Not under a question, a list or an output that hides the transcript: it would go unseen.
            if (tab.Diff is null && tab.Picker is null && !client.IsAsking && !tab.IsOpening)
            {
                tab.ClearTranscript();
                Notice("Screen cleared, the agent still remembers");
            }
            Redraw();
            return;
        }
        if (ctrl && key.Key == ConsoleKey.K)
        {
            if (tab.LastAnswer is not { Length: > 0 } answer) Notice("No answer to copy yet");
            else Copy(answer, "Answer copied");
            return;
        }
        if (ctrl && key.Key == ConsoleKey.T) { NewTab(); return; }

        if (client.IsAsking)
        {
            // Control keys only: text being typed when the question appears must not allow a tool.
            if (ctrl && key.Key == ConsoleKey.Y) { client.Answer(true); return; }
            if ((ctrl && key.Key == ConsoleKey.N) || key.Key == ConsoleKey.Escape) { client.Answer(false); return; }
            if (tab.Diff is not null && !ctrl && tab.Diff.HandleKey(key.Key)) return;
        }
        else if (tab.Picker is not null) { OnPickerKey(tab, tab.Picker, key, ctrl); return; }
        else if (tab.IsViewing)
        {
            if (key.Key == ConsoleKey.Escape || ctrl && key.Key == ConsoleKey.O) { tab.Look(null); return; }
            if (!ctrl && tab.Diff is not null && tab.Diff.HandleKey(key.Key)) return;
        }
        else if (ctrl && key.Key == ConsoleKey.O)
        {
            if (client.LastOutput is { } output) tab.Look(output);
            return;
        }
        else if (ctrl && key.Key == ConsoleKey.S)
        {
            if (!tab.Sessions.CanSwitch) tab.Show(EntryKind.Detail, "The sessions are managed by the server given with --url.");
            else if (client.IsBusy) tab.Show(EntryKind.Detail, "Stop the request, or wait for its end, to change session. Ctrl+T opens another one in a new tab.");
            else if (!tab.IsOpening) tab.Pick(name => WhereIsOpen(name) is not null);
            return;
        }
        if (ctrl && key.Key == ConsoleKey.P) { Attach(); return; }
        // Most terminals paste by themselves, and only text: this is for those that pass the key on.
        if (ctrl && key.Key == ConsoleKey.V) { Paste(); return; }
        if (ctrl && key.Key == ConsoleKey.W) { CloseTab(); return; }
        if (key.Key == ConsoleKey.Escape)
        {
            if (client.IsBusy) client.Stop();
            else { History.Reset(); input.Clear(); tab.Image = null; Changed(tab); }
            return;
        }

        if (key.Key is ConsoleKey.UpArrow or ConsoleKey.DownArrow)
        {
            var up = key.Key == ConsoleKey.UpArrow;
            // In a message of several lines being written, the arrows move between its lines.
            if (!ctrl && !History.IsBrowsing && input.Text.Contains('\n')) input.HandleInput(key);
            else if (ctrl || ViewModel.Options.Mouse) Recall(input, up);
            else if (up) tab.Transcript.ScrollUp();
            else tab.Transcript.ScrollDown();
            return;
        }
        if (tab.ScrollTranscript(key)) return;

        if (key.Key == ConsoleKey.Enter)
        {
            // A line feed is what Ctrl+J sends, and Ctrl+Enter in some terminals: it works where Shift+Enter cannot be told from Enter.
            if (key.Modifiers != 0 || key.KeyChar == '\n' || ShiftKey.IsDown)
            {
                History.Reset();
                input.HandleInput(NewLine);
                return;
            }
            // "exit" quits at any time.
            if (tab.IsOpening && !input.Text.Trim().Equals("exit", StringComparison.OrdinalIgnoreCase)) return;
            if (tab.Image is not null && input.Text.Trim().Length == 0) { Notice("Write what you want to know about the image"); return; }
        }
        var before = input.Text;
        input.HandleInput(key);
        if (input.Text != before) History.Reset();
    }

    private void OnPickerKey(ChatTab tab, SessionView picker, ConsoleKeyInfo key, bool ctrl)
    {
        if (tab.Deleting is { } name)
        {
            if (ctrl && key.Key == ConsoleKey.Y)
            {
                tab.Deleting = null;
                // It may have been opened in another tab since the question.
                if (WhereIsOpen(name) is null)
                {
                    try { Sessions.Delete(name); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { tab.Show(EntryKind.Error, $"'{name}' was not deleted: {ex.Message}"); }
                }
                picker.Reload();
                Changed(tab);
            }
            else if (ctrl && key.Key == ConsoleKey.N || key.Key == ConsoleKey.Escape) { tab.Deleting = null; Changed(tab); }
            return;
        }
        if (key.Key == ConsoleKey.Escape && picker.ClearTyped()) return;
        if (key.Key == ConsoleKey.Escape || ctrl && key.Key is (ConsoleKey.S or ConsoleKey.W))
        {
            tab.ClosePicker();
            if (tab.Sessions.Current is null && _tabs.Count > 1) CloseTab();   // a new tab without a session is of no use
            return;
        }
        if (ctrl && key.Key == ConsoleKey.D)
        {
            // An open session would be written again by its server.
            if (picker.Selected is { } session && WhereIsOpen(session.Name) is null) { tab.Deleting = session.Name; Changed(tab); }
            return;
        }
        if (key.Key == ConsoleKey.Enter)
        {
            var open = picker.Selected?.Name ?? (picker.NewName is { } wanted && Sessions.Refuse(wanted) is null ? wanted : null);
            if (open is null) return;
            tab.ClosePicker();
            if (WhereIsOpen(open) is { } there)
            {
                // Two agents in one session would overwrite its conversation: go to the tab it is in.
                if (there == tab) return;
                if (tab.Sessions.Current is null) CloseTab();
                Activate(_tabs.IndexOf(there));
            }
            else if (_tabs.Any(t => t.Opening is { } o && o.Equals(open, StringComparison.OrdinalIgnoreCase))) tab.Show(EntryKind.Detail, $"'{open}' is being opened in another tab.");
            else tab.Open(open);
            return;
        }
        if (!ctrl) picker.HandleKey(key);
    }

    private static ConsoleKeyInfo NewLine => new('\r', ConsoleKey.Enter, false, true, false);

    private void Recall(TextAreaNode input, bool up)
    {
        var text = up ? History.Previous(input.Text) : History.Next(input.Text);
        if (text is not null) Write(input, text);
    }

    private static void Write(TextAreaNode input, string text)
    {
        input.Clear();
        if (text.Contains('\n') && text.Length <= 2000 && !text.Any(c => c != '\n' && char.IsControl(c)))
        {
            // Typed back, since setting a text of several lines would fold it into "[Pasted 3 lines]".
            foreach (var c in text) input.HandleInput(c == '\n' ? NewLine : new ConsoleKeyInfo(c, ConsoleKey.None, false, false, false));
            return;
        }
        input.Text = text;
        input.MoveCursorToEnd();
    }
}
