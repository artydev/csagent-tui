using Termina.Terminal;

namespace CsAgentTui;

/// <summary>One set of colours. Without a background of its own, the terminal's is kept, with its text colour.</summary>
public sealed record Palette
{
    public Color? Background { get; init; }
    public Color Text { get; init; } = Color.Default;
    public required Color Muted { get; init; }
    /// <summary>The frame of the message box when it is ready, and what is chosen.</summary>
    public required Color Accent { get; init; }
    /// <summary>The frame and the status while the agent works, and the commands it runs.</summary>
    public required Color Working { get; init; }
    /// <summary>The open session.</summary>
    public required Color Session { get; init; }
    /// <summary>The mark of the user's messages, and git.</summary>
    public required Color Prompt { get; init; }
    public required Color Heading { get; init; }
    public required Color Code { get; init; }
    public required Color Good { get; init; }
    public required Color Bad { get; init; }
    /// <summary>A question that waits for an answer, or a warning.</summary>
    public required Color Attention { get; init; }
    /// <summary>The background of the text selected with the mouse, and the text on it.</summary>
    public Color Selected { get; init; } = Color.FromRgb(62, 99, 178);
    public Color SelectedText { get; init; } = Color.FromRgb(255, 255, 255);
    /// <summary>The bar at the top.</summary>
    public required Color Bar { get; init; }
    public Color BarTitle { get; init; } = Color.FromRgb(255, 255, 255);
    public Color BarText { get; init; } = Color.FromRgb(255, 255, 255);
}

/// <summary>The colours and words of the interface, in one place. CSAGENT_TUI_THEME names the palette.</summary>
public static class Theme
{
    /// <summary>The colours of the Obsidian note-taking application, in its dark mode.</summary>
    private static readonly Palette Obsidian = new()
    {
        Background = Hex(0x1E1E1E), Text = Hex(0xDADADA), Muted = Hex(0x8F8F8F),
        Accent = Hex(0x8A5CF5), Working = Hex(0x53DFDD), Session = Hex(0xFA99CD), Prompt = Hex(0xA882FF), Heading = Hex(0xA882FF),
        Code = Hex(0x53DFDD), Good = Hex(0x44CF6E), Bad = Hex(0xFB464C), Attention = Hex(0xE9973F), Selected = Hex(0x5B3FA8),
        Bar = Hex(0x363636), BarTitle = Hex(0xA882FF), BarText = Hex(0xB3B3B3),
    };

    /// <summary>The Obsidian colour scheme of code editors (Notepad++, Visual Studio).</summary>
    private static readonly Palette ObsidianCode = new()
    {
        Background = Hex(0x293134), Text = Hex(0xE0E2E4), Muted = Hex(0x8A989F),
        Accent = Hex(0x93C763), Working = Hex(0xFFCD22), Session = Hex(0xFFCD22), Prompt = Hex(0xEC7600), Heading = Hex(0x93C763),
        Code = Hex(0x7FA6CC), Good = Hex(0x93C763), Bad = Hex(0xE5645E), Attention = Hex(0xEC7600), Selected = Hex(0x4D6B7A),
        Bar = Hex(0x1B2225), BarTitle = Hex(0x93C763), BarText = Hex(0x9AA8AF),
    };

    /// <summary>The Dracula colour scheme (draculatheme.com). Its grey, 6272A4, is lighter here: it is hard to read as small text.</summary>
    private static readonly Palette Dracula = new()
    {
        Background = Hex(0x282A36), Text = Hex(0xF8F8F2), Muted = Hex(0x8E9AC6),
        Accent = Hex(0xBD93F9), Working = Hex(0xF1FA8C), Session = Hex(0xFF79C6), Prompt = Hex(0xFF79C6), Heading = Hex(0xBD93F9),
        Code = Hex(0x8BE9FD), Good = Hex(0x50FA7B), Bad = Hex(0xFF5555), Attention = Hex(0xFFB86C), Selected = Hex(0x44475A), SelectedText = Hex(0xF8F8F2),
        Bar = Hex(0x191A21), BarTitle = Hex(0xBD93F9), BarText = Hex(0x8E9AC6),
    };

    private static readonly Palette Vivid = new()
    {
        Muted = Hex(0x848CA5), Accent = Hex(0x0099FF), Working = Hex(0x915EFF), Session = Hex(0xE040FB), Prompt = Hex(0xFF4081),
        Heading = Hex(0x915EFF), Code = Hex(0x00B0CC), Good = Hex(0x00BE50), Bad = Hex(0xFF3D57), Attention = Hex(0xFF9100), Bar = Hex(0x6A35E0),
    };

    private static readonly Palette Calm = new()
    {
        Muted = Hex(0x80848E), Accent = Hex(0x4A90D9), Working = Hex(0x80848E), Session = Hex(0xE040FB), Prompt = Hex(0x4A90D9),
        Heading = Hex(0x80848E), Code = Hex(0x4A90D9), Good = Hex(0x3FA05C), Bad = Hex(0xD65454), Attention = Hex(0xC9922E), Bar = Hex(0x35618F),
    };

    private static readonly Palette Colors = Environment.GetEnvironmentVariable("CSAGENT_TUI_THEME")?.Trim().ToLowerInvariant() switch
    {
        "obsidian" => Obsidian,
        "obsidian-code" => ObsidianCode,
        "vivid" => Vivid,
        "calm" => Calm,
        _ => Dracula,
    };

    public static Color? Background => Colors.Background;
    public static Color Text => Colors.Text;
    public static Color Muted => Colors.Muted;
    public static Color Accent => Colors.Accent;
    public static Color Working => Colors.Working;
    public static Color Session => Colors.Session;
    public static Color Prompt => Colors.Prompt;
    public static Color Heading => Colors.Heading;
    public static Color Code => Colors.Code;
    public static Color Good => Colors.Good;
    public static Color Bad => Colors.Bad;
    public static Color Attention => Colors.Attention;
    public static Color Selected => Colors.Selected;
    public static Color SelectedText => Colors.SelectedText;
    public static Color Bar => Colors.Bar;
    public static Color BarTitle => Colors.BarTitle;
    public static Color BarText => Colors.BarText;
    public static Color BarLine => Colors.Accent;

    private static Color Hex(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    /// <summary>The colour of a tool call, by what it does: look, change, run, or go out on the network.</summary>
    public static Color Of(string verb) => verb switch
    {
        "Read" or "List" or "Tree" or "Search" => Code,
        "Write" or "Edit" or "Move" or "Copy" or "Delete" => Good,
        "Run" => Working,
        _ when verb.StartsWith("Git ", StringComparison.Ordinal) => Prompt,
        _ => Accent,
    };

    /// <summary>A tool as a plain verb. A tool that is not known here keeps its own name.</summary>
    public static string Verb(string tool) => tool switch
    {
        "read_file" or "read_json" or "read_msg" => "Read",
        "write_file" => "Write",
        "edit_file" => "Edit",
        "delete_file" => "Delete",
        "move_file" => "Move",
        "copy_file" => "Copy",
        "list_dir" => "List",
        "tree" => "Tree",
        "search_files" => "Search",
        "sh" or "run_terminal" => "Run",
        "fetch_url" => "Fetch",
        "web_search" => "Web search",
        "download_file" => "Download",
        "git_status" or "git_diff" or "git_log" or "git_add" or "git_commit" or "git_push" or "git_pull" or "git_fetch"
            or "git_branch" or "git_checkout" => "Git " + tool[4..],
        _ => tool,
    };
}
