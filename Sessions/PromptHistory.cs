using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CsAgentTui;

/// <summary>
/// The messages sent before, kept from one run to the next. Going up takes only those that start with what is
/// typed, and coming back down past the last one gives the draft back. As in a shell, a message that starts with
/// a space is not remembered.
/// </summary>
public sealed class PromptHistory
{
    private const int Kept = 500;

    private readonly string? _path;
    private readonly List<string> _entries = [];
    private int _at = -1;          // -1 when not browsing
    private string _draft = "";

    /// <param name="path">The file, or null to remember only this run.</param>
    public PromptHistory(string? path)
    {
        _path = path;
        if (path is null || !File.Exists(path)) return;
        try
        {
            var lines = File.ReadAllLines(path, Encoding.UTF8);
            foreach (var line in lines)
                if (Parse(line) is { } text) Push(text);
            if (lines.Length > Kept * 2)   // cut it now and then, not at each message
                File.WriteAllLines(path, _entries.Select(Format), new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "csagent-tui", "history.jsonl");

    public bool IsBrowsing => _at >= 0;

    public void Add(string text)
    {
        Reset();
        if (text.Trim().Length == 0 || text[0] == ' ' || !Push(text) || _path is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var options = new FileStreamOptions { Mode = FileMode.Append, Access = FileAccess.Write, Share = FileShare.ReadWrite };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using var file = new FileStream(_path, options);
            file.Write(Encoding.UTF8.GetBytes(Format(text) + "\n"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }   // it still works for this run
    }

    /// <summary>The message before, or null when there is none.</summary>
    public string? Previous(string current)
    {
        if (!IsBrowsing) _draft = current;
        for (var i = (IsBrowsing ? _at : _entries.Count) - 1; i >= 0; i--)
            if (Matches(i, current)) return _entries[_at = i];
        return null;
    }

    /// <summary>The message after, the draft after the last one, or null when not browsing.</summary>
    public string? Next(string current)
    {
        if (!IsBrowsing) return null;
        for (var i = _at + 1; i < _entries.Count; i++)
            if (Matches(i, current)) return _entries[_at = i];
        _at = -1;
        return _draft;
    }

    /// <summary>Stops browsing: the text was edited, and is a new draft.</summary>
    public void Reset() => _at = -1;

    private bool Matches(int i, string current) =>
        _entries[i] != current && _entries[i].StartsWith(_draft, StringComparison.OrdinalIgnoreCase);

    private bool Push(string text)
    {
        if (_entries.Count > 0 && _entries[^1] == text) return false;
        _entries.Add(text);
        if (_entries.Count > Kept) _entries.RemoveAt(0);
        return true;
    }

    // One JSON string a line, so that a message of several lines stays one entry.
    private static string Format(string text) => JsonValue.Create(text).ToJsonString();

    private static string? Parse(string line)
    {
        try { return JsonNode.Parse(line) is JsonValue value && value.TryGetValue<string>(out var text) && text.Length > 0 ? text : null; }
        catch (JsonException) { return null; }
    }
}
