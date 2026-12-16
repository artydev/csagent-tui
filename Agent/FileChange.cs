using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CsAgentTui;

public enum DiffKind { Same, Added, Removed, Gap }

/// <param name="Number">The line's number in the new file, or in the old one for a removed line.</param>
public readonly record struct DiffLine(DiffKind Kind, int Number, string Text);

/// <summary>
/// What a file tool is about to do, worked out before it is allowed: the files are read here, and the edits
/// applied in memory by the same rules as CSAgent's own tools.
/// </summary>
public sealed record FileChange(string Title, IReadOnlyList<DiffLine> Lines, int Added, int Removed, IReadOnlyList<string> Notes)
{
    private const int Context = 3;
    private const int MaxBytes = 2_000_000;
    private const int MaxCells = 4_000_000;   // beyond, the middle of the diff is shown as replaced whole

    public string Summary => Added + Removed > 0 ? $"{Title}  +{Added} −{Removed}" : Title;

    /// <summary>A whole text, numbered, to look at.</summary>
    public static FileChange View(string title, string text) =>
        new(title, [.. Split(text).Select((line, i) => new DiffLine(DiffKind.Same, i + 1, Visible(line)))], 0, 0, []);

    /// <summary>Whether two previews show the same change, whatever their notes.</summary>
    public bool SameAs(FileChange other) => Title == other.Title && Added == other.Added && Removed == other.Removed && Lines.SequenceEqual(other.Lines);

    public static bool Handles(string tool) => tool is "write_file" or "edit_file" or "delete_file" or "move_file";

    /// <summary>Null when the arguments cannot be read: the raw call is shown then.</summary>
    public static FileChange? Preview(string tool, string arguments)
    {
        try
        {
            if (JsonNode.Parse(arguments) is not JsonObject args) return null;
            var change = tool switch
            {
                "write_file" => Write(Text(args, "path"), Text(args, "content")),
                "edit_file" => Edit(Text(args, "path"), args["edits"] as JsonArray),
                "delete_file" => Delete(Text(args, "path")),
                "move_file" => Move(Text(args, "source"), Text(args, "destination")),
                _ => null,
            };
            // CSAgent is meant to refuse these: the user should know where the file really is.
            var outside = new[] { "path", "source", "destination" }
                .Select(name => args[name] is JsonValue v && v.TryGetValue<string>(out var p) ? Path.GetFullPath(p) : null)
                .Where(p => p is not null && !IsInside(p)).Select(p => $"OUTSIDE the working folder: {p}");
            return change is null ? null : change with { Notes = [.. outside, .. change.Notes] };
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or ArgumentException
                                       or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    private static bool IsInside(string full)
    {
        var relative = Path.GetRelativePath(Directory.GetCurrentDirectory(), full);
        return relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) && !Path.IsPathRooted(relative);
    }

    private static string Text(JsonNode node, string name) =>
        node[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : throw new FormatException(name);

    private static FileChange Write(string path, string content)
    {
        var title = $"Write {path}";
        if (!File.Exists(path)) return Compare(title, "", content, "New file.");
        if (Read(path) is { } old) return Compare(title, old, content);
        return Compare(title, "", content, "Replaces a file that cannot be compared (binary, or too large): only the new text is shown.");
    }

    private static FileChange Edit(string path, JsonArray? edits)
    {
        var title = $"Edit {path}";
        if (edits is null || edits.Count == 0) throw new FormatException("edits");
        var pairs = edits.Select(e => (Old: Text(e!, "old_string"), New: Text(e!, "new_string"))).ToList();

        // CSAgent refuses the whole call in these cases: say so, and show what was asked.
        FileChange Asked(string note) => Compare(title,
            string.Join("\n", pairs.Select(p => p.Old)), string.Join("\n", pairs.Select(p => p.New)), note);
        FileChange Fails(string why) => Asked($"CSAgent will refuse this edit: {why}");

        if (!File.Exists(path)) return Fails("the file does not exist.");
        if (Read(path) is not { } old) return Asked("The file is binary or too large to compare: only the edited text is shown.");
        var text = old;
        foreach (var (from, to) in pairs)
        {
            var at = from.Length == 0 ? -1 : text.IndexOf(from, StringComparison.Ordinal);
            if (at < 0) return Fails("the text to replace is not in the file.");
            if (text.IndexOf(from, at + from.Length, StringComparison.Ordinal) >= 0) return Fails("the text to replace is there more than once.");
            text = text.Remove(at, from.Length).Insert(at, to);
        }
        return Compare(title, old, text);
    }

    private static FileChange Delete(string path)
    {
        var title = $"Delete {path}";
        if (!File.Exists(path)) return new(title, [], 0, 0, ["The file does not exist."]);
        return Read(path) is { } old
            ? Compare(title, old, "", "Deletes the file.")
            : new(title, [], 0, 0, [$"Deletes a file of {new FileInfo(path).Length:N0} bytes (binary, or too large to show)."]);
    }

    private static FileChange Move(string source, string destination) =>
        new($"Move {source} → {destination}", [], 0, 0,
            [File.Exists(destination) ? $"Replaces the existing '{destination}', whose content is lost." : "Nothing is replaced."]);

    /// <summary>The text of a file, or null when it is binary or too large.</summary>
    private static string? Read(string path)
    {
        if (new FileInfo(path).Length > MaxBytes) return null;
        var text = File.ReadAllText(path, Encoding.UTF8);
        return text.Contains('\0') ? null : text;
    }

    private static FileChange Compare(string title, string before, string after, params string[] notes)
    {
        var said = notes.ToList();
        bool crlfBefore = before.Contains("\r\n"), crlfAfter = after.Contains("\r\n");
        if (before.Contains('\n') && after.Contains('\n') && crlfBefore != crlfAfter)
            said.Add(crlfBefore ? "Line endings change from CRLF (Windows) to LF." : "Line endings change from LF to CRLF (Windows).");

        var lines = new List<DiffLine>();
        int added = 0, removed = 0;
        foreach (var line in Diff(Split(before), Split(after)))
        {
            lines.Add(line);
            if (line.Kind == DiffKind.Added) added++;
            else if (line.Kind == DiffKind.Removed) removed++;
        }
        if (added + removed == 0)
        {
            if (before == after) said.Add("The content does not change.");
            else if (said.Count == 0) said.Add("Only the line endings, or the end of the last line, change.");
        }
        return new(title, Fold(lines), added, removed, said);
    }

    private static string[] Split(string text)
    {
        if (text.Length == 0) return [];
        var lines = text.Replace("\r\n", "\n").Split('\n');
        return lines[^1].Length == 0 ? lines[..^1] : lines;
    }

    /// <summary>A line diff: the same start and end are set aside, and the longest common part found between them.</summary>
    private static IEnumerable<DiffLine> Diff(string[] a, string[] b)
    {
        int start = 0, endA = a.Length, endB = b.Length;
        while (start < endA && start < endB && a[start] == b[start]) start++;
        while (endA > start && endB > start && a[endA - 1] == b[endB - 1]) { endA--; endB--; }

        for (var i = 0; i < start; i++) yield return new(DiffKind.Same, i + 1, b[i]);

        int n = endA - start, m = endB - start, x = 0, y = 0;
        if ((long)n * m <= MaxCells)
        {
            // common[i, j]: the longest common part of what is left after i old and j new lines.
            var common = new int[n + 1, m + 1];
            for (var i = n - 1; i >= 0; i--)
                for (var j = m - 1; j >= 0; j--)
                    common[i, j] = a[start + i] == b[start + j] ? common[i + 1, j + 1] + 1 : Math.Max(common[i + 1, j], common[i, j + 1]);
            while (x < n && y < m)
            {
                if (a[start + x] == b[start + y]) { yield return new(DiffKind.Same, start + y + 1, b[start + y]); x++; y++; }
                else if (common[x + 1, y] >= common[x, y + 1]) { yield return new(DiffKind.Removed, start + x + 1, a[start + x]); x++; }
                else { yield return new(DiffKind.Added, start + y + 1, b[start + y]); y++; }
            }
        }
        for (; x < n; x++) yield return new(DiffKind.Removed, start + x + 1, a[start + x]);
        for (; y < m; y++) yield return new(DiffKind.Added, start + y + 1, b[start + y]);

        for (var i = endB; i < b.Length; i++) yield return new(DiffKind.Same, i + 1, b[i]);
    }

    /// <summary>Keeps a few unchanged lines around each change, and counts the others.</summary>
    private static List<DiffLine> Fold(List<DiffLine> lines)
    {
        var keep = new bool[lines.Count];
        for (var i = 0; i < lines.Count; i++)
            if (lines[i].Kind != DiffKind.Same)
                for (var j = Math.Max(0, i - Context); j <= Math.Min(lines.Count - 1, i + Context); j++) keep[j] = true;

        var folded = new List<DiffLine>();
        for (var i = 0; i < lines.Count;)
        {
            if (keep[i]) { folded.Add(lines[i++] with { Text = Visible(lines[i - 1].Text) }); continue; }
            var from = i;
            while (i < lines.Count && !keep[i]) i++;
            folded.Add(new(DiffKind.Gap, 0, $"{i - from} unchanged line{(i - from > 1 ? "s" : "")}"));
        }
        return folded;
    }

    /// <summary>
    /// A line with nothing hidden: control characters and the invisible ones that can disguise code
    /// (text direction, zero width) are written out, since this is what the user decides on.
    /// </summary>
    private static string Visible(string line)
    {
        var text = new StringBuilder(line.Length);
        foreach (var c in line)
        {
            if (c == '\t') text.Append("    ");
            else if (c < 32) text.Append((char)(0x2400 + c));
            else if (char.IsControl(c) || (int)c is 0x2028 or 0x2029 || char.GetUnicodeCategory(c) == UnicodeCategory.Format)
                text.Append($"<U+{(int)c:X4}>");
            else text.Append(c);
        }
        return text.ToString();
    }
}
