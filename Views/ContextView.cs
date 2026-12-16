using Termina.Layout;
using Termina.Rendering;
using Termina.Terminal;

namespace CsAgentTui;

/// <summary>The right end of the status line: the session, then the model. The model goes first when there is no room.</summary>
public sealed class ContextView : LayoutNode
{
    private readonly string _session, _model;

    public ContextView(string session, string model)
    {
        (_session, _model) = (Markdown.Clean(session), Markdown.Clean(model));
        WidthConstraint = new SizeConstraint.Fill();
        HeightConstraint = new SizeConstraint.Fixed(1);
    }

    public override Size Measure(Size available) => new(available.Width, 1);

    public override void Render(IRenderContext context, Rect bounds)
    {
        const int margin = 2;
        var room = bounds.Width - margin;
        if (room <= 0 || bounds.Height <= 0) return;
        var area = context.CreateSubContext(bounds);

        var session = DisplayWidth.TruncateToColumns(_session, room);
        var model = _model.Length == 0 ? "" : session.Length == 0 ? _model : " · " + _model;
        if (DisplayWidth.GetColumnCount(session) + DisplayWidth.GetColumnCount(model) > room) model = "";
        var x = room - DisplayWidth.GetColumnCount(session) - DisplayWidth.GetColumnCount(model);

        area.SetForeground(Theme.Session);
        area.SetDecoration(TextDecoration.Bold);
        area.WriteAt(x, 0, session);
        area.ResetColors();
        area.SetForeground(Theme.Muted);
        area.WriteAt(x + DisplayWidth.GetColumnCount(session), 0, model);
        area.ResetColors();
    }
}
