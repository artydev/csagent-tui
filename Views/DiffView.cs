using Termina.Layout;
using Termina.Rendering;
using Termina.Terminal;

namespace CsAgentTui;

/// <summary>A scrolling view of a <see cref="FileChange"/>, or of a whole tool output: numbered lines, long ones wrapped so that nothing is cut.</summary>
public sealed class DiffView : LayoutNode
{
    private readonly record struct Row(string Text, Color Color);

    private readonly FileChange _change;
    private readonly Action _redraw;
    private List<Row> _rows = [];
    private int _width, _height = 1, _top;

    public DiffView(FileChange change, Action redraw)
    {
        (_change, _redraw) = (change, redraw);
        WidthConstraint = new SizeConstraint.Fill();
        HeightConstraint = new SizeConstraint.Fill();
    }

    public override Size Measure(Size available) => available;

    public override void Render(IRenderContext context, Rect bounds)
    {
        if (!bounds.HasArea) return;
        if (bounds.Width != _width) _rows = Layout(_change, _width = bounds.Width);
        _height = bounds.Height;
        _top = Math.Clamp(_top, 0, Last);

        var area = context.CreateSubContext(bounds);
        // The last row says how much is left to see.
        var more = _rows.Count > _height;
        var shown = more ? _height - 1 : _height;
        for (var y = 0; y < shown && _top + y < _rows.Count; y++)
        {
            area.SetForeground(_rows[_top + y].Color);
            area.WriteAt(0, y, _rows[_top + y].Text);
            area.ResetColors();
        }
        if (!more) return;
        var below = Math.Max(0, _rows.Count - _top - shown);
        area.SetForeground(Theme.Muted);
        area.WriteAt(0, _height - 1, DisplayWidth.TruncateToColumns(below > 0 ? $"↓ {below} more lines" : "end", _width));
        area.ResetColors();
    }

    private int Page => Math.Max(1, _height - 2);
    private int Last => Math.Max(0, _rows.Count > _height ? _rows.Count - _height + 1 : 0);

    /// <summary>The arrows, Page Up/Down, Home and End.</summary>
    public bool HandleKey(ConsoleKey key)
    {
        int? to = key switch
        {
            ConsoleKey.UpArrow => _top - 1,
            ConsoleKey.DownArrow => _top + 1,
            ConsoleKey.PageUp => _top - Page,
            ConsoleKey.PageDown => _top + Page,
            ConsoleKey.Home => 0,
            ConsoleKey.End => Last,
            _ => null,
        };
        if (to is null) return false;
        ScrollTo(to.Value);
        return true;
    }

    public void ScrollBy(int rows) => ScrollTo(_top + rows);

    private void ScrollTo(int row)
    {
        _top = Math.Clamp(row, 0, Last);
        _redraw();
    }

    private static List<Row> Layout(FileChange change, int width)
    {
        var rows = new List<Row>();
        var digits = change.Lines.Count == 0 ? 1 : change.Lines.Max(l => l.Number).ToString().Length;
        foreach (var note in change.Notes) Wrap("", note, Theme.Attention);
        foreach (var line in change.Lines)
        {
            var (mark, color) = Style(line.Kind);
            Wrap(line.Kind == DiffKind.Gap ? "" : $"{line.Number.ToString().PadLeft(digits)} {mark} ", line.Kind == DiffKind.Gap ? $"··· {line.Text}" : line.Text, color);
        }
        return rows;

        void Wrap(string prefix, string text, Color color)
        {
            var room = Math.Max(4, width - prefix.Length);
            var at = 0;
            do
            {
                var length = DisplayWidth.GetStringIndexForColumnCount(text[at..], room);
                if (length <= 0) length = text.Length - at;
                rows.Add(new((at == 0 ? prefix : new string(' ', prefix.Length)) + text.Substring(at, length), color));
                at += length;
            } while (at < text.Length);
        }
    }

    public static (char Mark, Color Color) Style(DiffKind kind) => kind switch
    {
        DiffKind.Added => ('+', Theme.Good),
        DiffKind.Removed => ('-', Theme.Bad),
        DiffKind.Gap => (' ', Theme.Muted),
        _ => (' ', Theme.Text),
    };
}
