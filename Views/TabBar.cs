using Termina.Layout;
using Termina.Rendering;
using Termina.Terminal;

namespace CsAgentTui;

/// <summary>The line of tabs: its key, the session, and a mark for what its agent is doing.</summary>
public sealed class TabBar : LayoutNode
{
    private readonly IReadOnlyList<ChatTab> _tabs;
    private readonly Func<int> _active;
    private readonly List<(int From, int To, int Tab)> _places = [];

    public TabBar(IReadOnlyList<ChatTab> tabs, Func<int> active)
    {
        (_tabs, _active) = (tabs, active);
        WidthConstraint = new SizeConstraint.Fill();
        HeightConstraint = new SizeConstraint.Fixed(1);
    }

    /// <summary>The tab at a column, or -1.</summary>
    public int At(int x)
    {
        foreach (var (from, to, tab) in _places)
            if (x >= from && x < to) return tab;
        return -1;
    }

    public override Size Measure(Size available) => new(available.Width, 1);

    public override void Render(IRenderContext context, Rect bounds)
    {
        if (!bounds.HasArea) return;
        var area = context.CreateSubContext(bounds);
        var active = _active();

        // Names are cut to share the line, and the first tabs leave it when the active one would not fit.
        var each = Math.Max(6, (bounds.Width - 2) / Math.Max(1, _tabs.Count) - 8);
        var names = _tabs.Select(t => DisplayWidth.TruncateToColumns(Markdown.Clean(t.Name), Math.Min(each, 24))).ToList();
        int Width(int i) => DisplayWidth.GetColumnCount(names[i]) + 8;
        var first = 0;
        while (first < active && Enumerable.Range(first, active - first + 1).Sum(Width) > bounds.Width - 2) first++;

        var x = 1;
        _places.Clear();
        for (var i = first; i < _tabs.Count && x < bounds.Width - 4; i++)
        {
            var on = i == active;
            var start = x;
            var (mark, color) = _tabs[i].State switch
            {
                TabState.Asking => ('!', Theme.Attention),
                TabState.Working => (_tabs[i].SpinnerNow, Theme.Working),
                TabState.Finished => ('✓', Theme.Good),
                _ => (' ', Theme.Muted),
            };
            Write($" F{i + 1} ", on ? Theme.Session : Theme.Muted, on);
            Write(names[i], on ? Theme.Session : _tabs[i].State == TabState.Asking ? Theme.Attention : Theme.Muted, on || _tabs[i].State == TabState.Asking);
            Write($" {mark} ", color, true);
            _places.Add((start, x, i));
            Write("│", Theme.Muted, false);
        }

        void Write(string text, Color color, bool bold)
        {
            area.SetForeground(color);
            if (bold) area.SetDecoration(TextDecoration.Bold);
            area.WriteAt(x, 0, text);
            area.ResetColors();
            x += DisplayWidth.GetColumnCount(text);
        }
    }
}
