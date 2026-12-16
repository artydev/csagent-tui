using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CsAgentTui;

/// <param name="Last">The last message the user sent in it.</param>
public sealed record Session(string Name, DateTime Used, int Messages, string Last);

public readonly record struct PastMessage(bool FromUser, string Text);

/// <summary>The sessions of the current folder, as CSAgent keeps them: a folder each, with a conversation.json in it.</summary>
public static class Sessions
{
    public const string DefaultName = "agent_memory";

    private const string Conversation = "conversation.json";

    // Every file a session owns (MemoryPaths.FileNames in CSAgent). Nothing else is ever deleted.
    private static readonly string[] Files = [Conversation, "exact.json", "semantic.json", "summary.json", "archive.jsonl"];

    // What CSAgent adds to the conversation for the model: nobody wrote it.
    private static readonly string[] Markers = ["[MEMORY]", "[SESSION CONTEXT]", "[CONVERSATION SUMMARY]", "[RECALL]"];

    public static List<Session> List()
    {
        var sessions = new List<Session>();
        foreach (var folder in Directory.EnumerateDirectories("."))
        {
            var file = new FileInfo(Path.Combine(folder, Conversation));
            if (!file.Exists) continue;
            var messages = Read(file.FullName);
            sessions.Add(new(Path.GetFileName(folder), file.LastWriteTime, messages.Count,
                messages.LastOrDefault(m => m.FromUser).Text ?? ""));
        }
        return [.. sessions.OrderByDescending(s => s.Used)];
    }

    /// <summary>What the user and the assistant wrote, without the tools and the notes meant for the model.</summary>
    public static List<PastMessage> Read(string path)
    {
        var messages = new List<PastMessage>();
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (JsonNode.Parse(file) is not JsonArray all) return messages;
            foreach (var message in all)
            {
                var role = Text(message?["role"]);
                if (role is not ("user" or "assistant")) continue;
                var text = message!["content"] is JsonArray parts
                    ? string.Join("\n", parts.Select(p => Text(p?["text"])).Where(t => t.Length > 0))
                    : Text(message["content"]);
                if (text.Trim().Length > 0 && !Markers.Any(m => text.StartsWith(m, StringComparison.Ordinal)))
                    messages.Add(new(role == "user", text));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { }
        return messages;
    }

    public static List<PastMessage> Of(string name) => Read(Path.Combine(name, Conversation));

    /// <summary>Why a new session cannot have this name, or null when it can.</summary>
    public static string? Refuse(string name)
    {
        if (name.Length == 0 || !name.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.') || name[0] is '-' or '.' || name[^1] == '.')
            return "Use letters, digits, - and _";
        var stem = name.Split('.')[0].ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" || stem.Length == 4 && stem[..3] is "COM" or "LPT" && char.IsDigit(stem[^1]))
            return "Windows reserves this name";
        // CSAgent would put its files among those of the project.
        return Directory.Exists(name) || File.Exists(name) ? $"'{name}' is already in this folder, and is not a session" : null;
    }

    /// <summary>Deletes the files of a session, then its folder when nothing else is in it.</summary>
    public static void Delete(string name)
    {
        if (Path.GetFileName(name) != name || !File.Exists(Path.Combine(name, Conversation))) return;
        foreach (var file in Files) File.Delete(Path.Combine(name, file));
        if (!Directory.EnumerateFileSystemEntries(name).Any()) Directory.Delete(name);
    }

    private static string Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : "";
}
