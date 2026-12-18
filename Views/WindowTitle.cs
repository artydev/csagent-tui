namespace CsAgentTui;

/// <summary>The title of the terminal's window or tab: it tells what the agents do when they are not on screen.</summary>
public sealed class WindowTitle
{
    private string? _shown, _before;

    /// <summary>The most pressing first: a question, then work going on, then what has finished.</summary>
    public void Show(IReadOnlyList<ChatTab> tabs, ChatTab active, ChatTab? done)
    {
        var working = tabs.Where(t => t.State == TabState.Working).ToList();
        var state =
            tabs.FirstOrDefault(t => t.State == TabState.Asking) is { } asking ? $"! {asking.Name}"
            : working.Count > 1 ? $"● {working.Count} agents"
            : working.Count == 1 ? $"● {working[0].Name}"
            : (done ?? tabs.FirstOrDefault(t => t.State == TabState.Finished)) is { } finished ? $"✓ {finished.Name}"
            : active.Name;
        Set($"{Markdown.Clean(state).Replace('\n', ' ')} - CSAgent");
    }

    private void Set(string title)
    {
        if (title == _shown) return;
        if (_shown is null)
        {
            if (OperatingSystem.IsWindows()) _before = Console.Title;
            else Console.Out.Write("\x1b[22;0t");   // the terminal keeps the one before
        }
        _shown = title;
        if (OperatingSystem.IsWindows()) Console.Title = title;
        else Console.Out.Write($"\x1b]0;{title}\x1b\\");
    }

    /// <summary>Puts back the title there was.</summary>
    public void Restore()
    {
        if (_shown is null) return;
        if (!OperatingSystem.IsWindows()) Console.Out.Write("\x1b[23;0t");
        else if (_before is not null) Console.Title = _before;
        _shown = null;
    }
}
