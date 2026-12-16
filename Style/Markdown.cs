using System.Text;
using System.Text.RegularExpressions;
using Termina.Components.Streaming;
using Termina.Terminal;

namespace CsAgentTui;

/// <summary>
/// The Markdown models write most, as styled text: headings, lists, fenced code, **bold** and `code`.
/// Anything else is shown as it was written.
/// </summary>
public static partial class Markdown
{
    [GeneratedRegex(@"`[^`\n]+`|\*\*[^*\n]+\*\*")]
    private static partial Regex Inline();

    [GeneratedRegex(@"^(\s*)[-*+]\s+")]
    private static partial Regex Bullet();

    [GeneratedRegex(@"^#{1,6}\s+")]
    private static partial Regex Heading();

    [GeneratedRegex(@"\x1b\[[0-9;?]*[ -/]*[@-~]|\x1b\][^\x07\x1b]*(\x07|\x1b\\)")]
    private static partial Regex Escape();

    /// <summary>Text from the model or a tool without the sequences and control characters that could drive the terminal.</summary>
    public static string Clean(string text)
    {
        text = Escape().Replace(text, "").Replace("\r\n", "\n").Replace("\t", "    ");
        var clean = new StringBuilder(text.Length);
        foreach (var c in text)
            if (c == '\n' || !char.IsControl(c)) clean.Append(c);
        return clean.ToString();
    }

    private static readonly TextStyle Plain = new(Theme.Text);
    private static readonly TextStyle Bold = new(Theme.Text, Color.Default, TextDecoration.Bold);
    private static readonly TextStyle Code = new(Theme.Code);
    private static readonly TextStyle Title = new(Theme.Heading, Color.Default, TextDecoration.Bold);
    private static readonly TextStyle Dim = new(Theme.Muted);

    /// <param name="width">The columns there are: a table that does not fit is shown as it was written.</param>
    public static IEnumerable<StyledSegment> Render(string text, int width)
    {
        var lines = Clean(text).Trim('\n').TrimEnd().Split('\n');
        var inCode = false;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                inCode = !inCode;
                var language = line.Trim().Trim('`').Trim();
                if (inCode && language.Length > 0) yield return new StyledSegment($"  {language}\n", Dim);
                continue;
            }
            if (inCode)
            {
                yield return new StyledSegment("  │ ", Code);
                yield return new StyledSegment(line + "\n", Plain);
                continue;
            }
            if (i + 1 < lines.Length && IsRow(line) && TableRule().IsMatch(lines[i + 1]))
            {
                var end = i + 2;
                while (end < lines.Length && IsRow(lines[end])) end++;
                if (Table(lines[i..end], width) is { } table)
                {
                    foreach (var segment in table) yield return segment;
                    i = end - 1;
                    continue;
                }
            }
            if (Heading().Match(line) is { Success: true } heading)
            {
                yield return new StyledSegment(Strip(line[heading.Length..]) + "\n", Title);
                continue;
            }
            if (Rule().IsMatch(line))
            {
                yield return new StyledSegment(new string('─', Math.Clamp(width, 3, 40)) + "\n", Dim);
                continue;
            }
            var rest = line;
            if (Bullet().Match(line) is { Success: true } bullet)
            {
                yield return new StyledSegment(bullet.Groups[1].Value + "• ", Title);
                rest = line[bullet.Length..];
            }
            var at = 0;
            foreach (Match match in Inline().Matches(rest))
            {
                if (match.Index > at) yield return new StyledSegment(rest[at..match.Index], Plain);
                yield return match.Value[0] == '`' ? new StyledSegment(match.Value[1..^1], Code) : new StyledSegment(match.Value[2..^2], Bold);
                at = match.Index + match.Length;
            }
            yield return new StyledSegment(rest[at..] + "\n", Plain);
        }
    }

    [GeneratedRegex(@"^\s*\|?\s*:?-{2,}:?\s*(\|\s*:?-{2,}:?\s*)*\|?\s*$")]
    private static partial Regex TableRule();

    [GeneratedRegex(@"^\s*([-*_])(\s*\1){2,}\s*$")]
    private static partial Regex Rule();

    private static bool IsRow(string line) => line.TrimStart().StartsWith('|');

    private static string Strip(string text) =>
        Inline().Replace(text, match => match.Value[0] == '`' ? match.Value[1..^1] : match.Value[2..^2]);

    private static List<StyledSegment>? Table(string[] lines, int width)
    {
        static string[] Cells(string line) =>
            [.. line.Trim().Trim('|').Replace("\\|", "\u0001").Split('|').Select(c => Strip(c.Trim()).Replace('\u0001', '|'))];

        var rows = lines.Where((_, i) => i != 1).Select(Cells).ToList();
        var columns = rows.Max(r => r.Length);
        var widths = new int[columns];
        foreach (var row in rows)
            for (var c = 0; c < row.Length; c++) widths[c] = Math.Max(widths[c], DisplayWidth.GetColumnCount(row[c]));
        if (widths.Sum() + 2 * (columns - 1) > width) return null;

        var table = new List<StyledSegment>();
        for (var r = 0; r < rows.Count; r++)
        {
            var line = string.Join("  ", Enumerable.Range(0, columns).Select(c =>
            {
                var cell = c < rows[r].Length ? rows[r][c] : "";
                return cell + new string(' ', widths[c] - DisplayWidth.GetColumnCount(cell));
            }));
            table.Add(new StyledSegment(line.TrimEnd() + "\n", r == 0 ? Title : Plain));
            if (r == 0) table.Add(new StyledSegment(string.Join("  ", widths.Select(w => new string('─', Math.Max(1, w)))) + "\n", Dim));
        }
        return table;
    }
}
