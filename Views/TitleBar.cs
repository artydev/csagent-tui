using Termina.Layout;
using Termina.Rendering;
using Termina.Terminal;

namespace CsAgentTui;

/// <summary>The top of the screen: the title, and the folder the agents work in.</summary>
public sealed class TitleBar : LayoutNode
{
    public const string Title = "CSAgent - TUI";

    /// <summary>Empty rows above the title.</summary>
    private const int Padding = 1;

    /// <summary>The padding, the title, and the line under it.</summary>
    public const int Rows = Padding + 2;

    private readonly string _folder;

    public TitleBar(string folder)
    {
        _folder = Markdown.Clean(folder).Replace('\n', ' ');
        WidthConstraint = new SizeConstraint.Fill();
        HeightConstraint = new SizeConstraint.Fixed(Rows);
    }

    public override Size Measure(Size available) => new(available.Width, Rows);

    public override void Render(IRenderContext context, Rect bounds)
    {
        if (!bounds.HasArea) return;
        var area = context.CreateSubContext(bounds);
        area.SetBackground(Theme.Bar);
        area.Fill(0, 0, bounds.Width, Padding + 1);

        var title = DisplayWidth.TruncateToColumns(Title, bounds.Width);
        var left = (bounds.Width - title.Length) / 2;
        area.SetForeground(Theme.BarTitle);
        area.SetDecoration(TextDecoration.Bold);
        area.WriteAt(left, Padding, title);
        area.ResetColors();

        // The folder takes what is left on the right. The end of a path says more than its start.
        var room = bounds.Width - left - title.Length - 5;
        if (room >= 8)
        {
            var folder = DisplayWidth.GetColumnCount(_folder) <= room ? _folder : "…" + DisplayWidth.TruncateStartToColumns(_folder, room - 1);
            area.SetBackground(Theme.Bar);
            area.SetForeground(Theme.BarText);
            area.WriteAt(bounds.Width - 2 - DisplayWidth.GetColumnCount(folder), Padding, folder);
            area.ResetColors();
        }

        if (bounds.Height < Rows) return;
        area.SetForeground(Theme.BarLine);
        area.WriteAt(0, Rows - 1, new string('─', bounds.Width));
        area.ResetColors();
    }
}
