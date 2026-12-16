using Termina.Layout;
using Termina.Rendering;
using Termina.Terminal;

namespace CsAgentTui;

/// <summary>
/// The text selected with the mouse. It works on what the screen shows, and stays in the part where it started
/// (the conversation, a diff, the message), so that neither frames nor scrollbars are copied.
/// </summary>
public sealed class Selection
{
    private string[,] _cells = new string[0, 0];   // [row, column]: what is written there, "" for the second half of a wide character
    private Rect _part;
    private (int X, int Y) _from, _to;
    private DateTime _pressed;
    private bool _dragging;

    public bool IsActive { get; private set; }

    internal void Screen(string[,] cells) => _cells = cells;

    private int Rows => _cells.GetLength(0);
    private int Columns => _cells.GetLength(1);

    /// <summary>A press: where a selection can start. A second one at the same place takes the word.</summary>
    public bool Press(int x, int y, int top)
    {
        var twice = (x, y) == _from && DateTime.UtcNow - _pressed < TimeSpan.FromMilliseconds(450);
        Clear();
        if (y < 0 || y >= Rows || x < 0 || x >= Columns || y < top) return false;
        _part = PartAt(y, top);
        _from = _to = Inside(x, y);
        (_pressed, _dragging) = (DateTime.UtcNow, true);
        if (twice && IsWord(_cells[_from.Y, _from.X]))
        {
            int left = _from.X, right = _from.X;
            while (left > _part.X && IsWord(_cells[y, left - 1])) left--;
            while (right < _part.Right - 1 && IsWord(_cells[y, right + 1])) right++;
            (_from, _to, IsActive, _pressed) = ((left, y), (right, y), true, default);
            return true;
        }
        return false;
    }

    public bool Drag(int x, int y)
    {
        if (!_dragging || _pressed == default) return false;   // a word is already chosen
        _to = Inside(x, y);
        IsActive |= _to != _from;
        return IsActive;
    }

    /// <summary>The end of the drag: the text to copy, or null when nothing is selected.</summary>
    public string? Release()
    {
        if (!_dragging) return null;
        _dragging = false;
        return IsActive ? Text() : null;
    }

    public bool Clear()
    {
        var was = IsActive;
        (IsActive, _dragging) = (false, false);
        return was;
    }

    public string Text()
    {
        var lines = new List<string>();
        foreach (var (y, left, right) in Spans())
        {
            var line = new System.Text.StringBuilder();
            for (var x = left; x <= right; x++) line.Append(_cells[y, x]);
            lines.Add(line.ToString().TrimEnd());
        }
        return string.Join('\n', lines).TrimEnd('\n');
    }

    internal void Draw(IRenderContext context)
    {
        if (!IsActive) return;
        foreach (var (y, left, right) in Spans())
        {
            context.ResetColors();
            context.SetForeground(Theme.SelectedText);
            context.SetBackground(Theme.Selected);
            for (var x = left; x <= right; x++)
                if (_cells[y, x].Length > 0) context.WriteAt(x, y, _cells[y, x]);
        }
        context.ResetColors();
    }

    private IEnumerable<(int Y, int Left, int Right)> Spans()
    {
        var (a, b) = (_from.Y, _from.X).CompareTo((_to.Y, _to.X)) <= 0 ? (_from, _to) : (_to, _from);
        for (var y = a.Y; y <= Math.Min(b.Y, Rows - 1); y++)
        {
            var left = y == a.Y ? a.X : _part.X;
            var right = Math.Min(y == b.Y ? b.X : _part.Right - 1, Columns - 1);
            if (left <= right) yield return (y, left, right);
        }
    }

    private (int, int) Inside(int x, int y) => (Math.Clamp(x, _part.X, _part.Right - 1), Math.Clamp(y, _part.Y, _part.Bottom - 1));

    /// <summary>The part of the screen at a row, read from the frames that are drawn. <paramref name="top"/> is the first row under the title and the tabs.</summary>
    private Rect PartAt(int y, int top)
    {
        var box = Rows - 1;
        while (box > top && _cells[box, 0] != "╭") box--;
        if (y == Rows - 1 || box <= top) return new(0, y, Columns, 1);
        if (y >= box) return new(3, box + 1, Math.Max(1, Columns - 4), Math.Max(1, Rows - box - 3));   // after the prompt mark
        return _cells[top, 0] == "╭"
            ? new(1, top + 1, Math.Max(1, Columns - 2), Math.Max(1, box - top - 2))
            : new(2, top, Math.Max(1, Columns - 3), Math.Max(1, box - top));                            // the margin, and the scrollbar
    }

    private static bool IsWord(string cell) => cell.Length > 0 && (char.IsLetterOrDigit(cell[0]) || "_-./\\:@#~".Contains(cell[0]) || char.IsSurrogate(cell[0]));
}

/// <summary>Draws the screen, keeps what was written in each cell, and marks the selection on it.</summary>
public sealed class SelectionLayer : ContainerNode
{
    private readonly Selection _selection;

    public SelectionLayer(ILayoutNode screen, Selection selection)
    {
        _selection = selection;
        AddChild(screen);
        WidthConstraint = new SizeConstraint.Fill();
        HeightConstraint = new SizeConstraint.Fill();
    }

    public override Size Measure(Size available) => available;

    public override void Render(IRenderContext context, Rect bounds)
    {
        if (!bounds.HasArea) return;
        var cells = new string[bounds.Height, bounds.Width];
        for (var y = 0; y < bounds.Height; y++)
            for (var x = 0; x < bounds.Width; x++) cells[y, x] = " ";

        var area = context.CreateSubContext(bounds);
        Children[0].Render(new Recorder(area, cells, 0, 0), new Rect(0, 0, bounds.Width, bounds.Height));
        _selection.Screen(cells);
        _selection.Draw(area);
    }

    /// <summary>Passes everything on, and notes the text.</summary>
    private sealed class Recorder(IRenderContext inner, string[,] cells, int left, int top) : IRenderContext
    {
        public int Width => inner.Width;
        public int Height => inner.Height;

        public void WriteAt(int x, int y, string text)
        {
            inner.WriteAt(x, y, text);
            if (y < 0 || y >= Height) return;
            foreach (var cell in DisplayWidth.EnumerateCells(text))
            {
                for (var i = 0; i < cell.ColumnWidth; i++)
                    if (x + i >= 0 && x + i < Width) Note(x + i, y, i == 0 ? cell.Text : "");
                x += cell.ColumnWidth;
            }
        }

        public void WriteAt(int x, int y, char c) => WriteAt(x, y, c.ToString());

        public void Fill(int x, int y, int width, int height, char c = ' ')
        {
            inner.Fill(x, y, width, height, c);
            for (var row = Math.Max(0, y); row < Math.Min(Height, y + height); row++)
                for (var column = Math.Max(0, x); column < Math.Min(Width, x + width); column++) Note(column, row, c.ToString());
        }

        public void Clear()
        {
            inner.Clear();
            for (var row = 0; row < Height; row++)
                for (var column = 0; column < Width; column++) Note(column, row, " ");
        }

        private void Note(int x, int y, string text)
        {
            if (top + y >= 0 && top + y < cells.GetLength(0) && left + x >= 0 && left + x < cells.GetLength(1)) cells[top + y, left + x] = text;
        }

        public void SetForeground(Color color) => inner.SetForeground(color);
        public void SetBackground(Color color) => inner.SetBackground(color);
        public void ResetColors() => inner.ResetColors();
        public void SetDecoration(TextDecoration decoration) => inner.SetDecoration(decoration);
        public void ApplyStyle(TextStyle style) => inner.ApplyStyle(style);
        public IRenderContext CreateSubContext(Rect bounds) => new Recorder(inner.CreateSubContext(bounds), cells, left + bounds.X, top + bounds.Y);
    }
}
