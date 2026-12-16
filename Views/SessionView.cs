using Termina.Layout;
using Termina.Rendering;
using Termina.Terminal;

namespace CsAgentTui;

/// <summary>The list of sessions: the arrows choose, and typing searches, or names a new one.</summary>
public sealed class SessionView : LayoutNode
{
    private readonly Func<string, bool> _isOpen;
    private readonly Action _redraw;
    private List<Session> _all;
    private string _typed = "";
    private int _at, _top;

    /// <param name="isOpen">Whether a session is open, in this tab or in another.</param>
    public SessionView(Func<string, bool> isOpen, Action redraw)
    {
        (_isOpen, _redraw, _all) = (isOpen, redraw, Sessions.List());
        WidthConstraint = new SizeConstraint.Fill();
        HeightConstraint = new SizeConstraint.Fill();
    }

    private List<Session> Shown => [.. _all.Where(s => s.Name.Contains(_typed, StringComparison.OrdinalIgnoreCase))];
    private bool OffersNew => _typed.Length > 0 && !_all.Any(s => s.Name.Equals(_typed, StringComparison.OrdinalIgnoreCase));

    /// <summary>The chosen session, or null on the line of a new one.</summary>
    public Session? Selected => Shown.ElementAtOrDefault(_at);
    /// <summary>The name typed for a new session, when its line is chosen.</summary>
    public string? NewName => Selected is null && OffersNew ? _typed : null;

    public bool HandleKey(ConsoleKeyInfo key)
    {
        if (key.Key == ConsoleKey.UpArrow) Move(-1);
        else if (key.Key == ConsoleKey.DownArrow) Move(1);
        else if (key.Key == ConsoleKey.PageUp) Move(-10);
        else if (key.Key == ConsoleKey.PageDown) Move(10);
        else if (key.Key == ConsoleKey.Backspace) { if (_typed.Length > 0) Type(_typed[..^1]); }
        else if (key.KeyChar == ' ') Type(_typed + "-");
        else if (char.IsLetterOrDigit(key.KeyChar) || key.KeyChar is '-' or '_' or '.') { if (_typed.Length < 60) Type(_typed + key.KeyChar); }
        else return false;
        return true;
    }

    /// <summary>Clears what is typed. False when there was nothing.</summary>
    public bool ClearTyped()
    {
        if (_typed.Length == 0) return false;
        Type("");
        return true;
    }

    public void Move(int by)
    {
        _at = Math.Clamp(_at + by, 0, Math.Max(0, Shown.Count + (OffersNew ? 1 : 0) - 1));
        _redraw();
    }

    public void Reload()
    {
        _all = Sessions.List();
        Move(0);
    }

    private void Type(string text)
    {
        _typed = text;
        _at = 0;
        _redraw();
    }

    public override Size Measure(Size available) => available;

    public override void Render(IRenderContext context, Rect bounds)
    {
        if (!bounds.HasArea) return;
        var area = context.CreateSubContext(bounds);
        var shown = Shown;

        Write(0, 1, _typed.Length > 0 ? _typed + "▏" : "Type to search, or to name a new session", _typed.Length > 0 ? Theme.Text : Theme.Muted);

        var rows = Math.Max(1, bounds.Height - 2);
        _top = Math.Clamp(_top, Math.Max(0, _at - rows + 1), _at);
        var names = Math.Clamp(shown.Select(s => DisplayWidth.GetColumnCount(s.Name)).DefaultIfEmpty(0).Max() + 2, 14, Math.Max(14, bounds.Width / 3));
        for (var y = 0; y < rows; y++)
        {
            var i = _top + y;
            if (i < shown.Count)
            {
                var session = shown[i];
                var open = _isOpen(session.Name);
                Mark(i, y);
                Write(y + 2, 3, DisplayWidth.TruncateToColumns(session.Name, names - 2), open ? Theme.Session : i == _at ? Theme.Accent : Theme.Text, open || i == _at);
                Write(y + 2, 3 + names, Ago(session.Used), Theme.Muted);
                Write(y + 2, 3 + names + 13, open ? "open" : $"{session.Messages} msg", open ? Theme.Session : Theme.Muted);
                Write(y + 2, 3 + names + 23, Markdown.Clean(session.Last).Replace('\n', ' '), Theme.Muted);
            }
            else if (i == shown.Count && OffersNew)
            {
                Mark(i, y);
                var refused = Sessions.Refuse(_typed);
                Write(y + 2, 3, refused is null ? $"New session '{_typed}'" : refused, refused is null ? i == _at ? Theme.Accent : Theme.Text : Theme.Attention, i == _at && refused is null);
            }
            else if (i == 0) Write(y + 2, 3, "No session in this folder yet.", Theme.Muted);
        }

        void Mark(int i, int y) { if (i == _at) Write(y + 2, 1, "❯", Theme.Accent); }

        void Write(int y, int x, string text, Color color, bool bold = false)
        {
            if (y >= bounds.Height || x >= bounds.Width - 1) return;
            area.SetForeground(color);
            if (bold) area.SetDecoration(TextDecoration.Bold);
            area.WriteAt(x, y, DisplayWidth.TruncateToColumns(text, bounds.Width - x - 1));
            area.ResetColors();
        }
    }

    private static string Ago(DateTime when)
    {
        var ago = DateTime.Now - when;
        return ago.TotalMinutes < 1 ? "now"
            : ago.TotalHours < 1 ? $"{(int)ago.TotalMinutes} min ago"
            : ago.TotalDays < 1 ? $"{(int)ago.TotalHours} h ago"
            : ago.TotalDays < 7 ? $"{(int)ago.TotalDays} d ago"
            : when.ToString("yyyy-MM-dd");
    }
}
