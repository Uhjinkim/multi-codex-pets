using System.Text.Json;

namespace MultiCodexPets.Core;

public sealed record OrcaMessageEvent(string Id, string SenderSessionId, string Type)
{
    public const string SoundKey = "orca-message-sent";
}

public sealed class OrcaMessageTracker
{
    private long? lastSequence;

    public void Reset() => lastSequence = null;

    /// <returns>Null when the history cannot be read.</returns>
    public List<OrcaMessageEvent>? Observe(string? json, IReadOnlyList<DetectedAgentSession> sessions)
    {
        List<(string Id, long Sequence, string Type, string From, string To, string? Pane)> rows;
        try
        {
            if (json is null) throw new JsonException();
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (!root.GetProperty("ok").GetBoolean()) throw new JsonException();
            rows = [.. root.GetProperty("result").GetProperty("messages").EnumerateArray().Select(row => (
                row.GetProperty("id").GetString() ?? throw new JsonException(),
                row.GetProperty("sequence").GetInt64(),
                row.GetProperty("type").GetString() ?? throw new JsonException(),
                row.GetProperty("from_handle").GetString() ?? throw new JsonException(),
                row.GetProperty("to_handle").GetString() ?? throw new JsonException(),
                row.Text("sender_pane_key")))];
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            Reset();
            return null;
        }

        var latest = rows.Count == 0 ? 0 : rows.Max(row => row.Sequence);
        var previous = lastSequence;
        lastSequence = latest;
        if (previous is null || latest < previous) return [];
        HashSet<string> seen = [];
        List<OrcaMessageEvent> events = [];
        foreach (var row in rows.OrderBy(row => row.Sequence))
        {
            if (row.Sequence <= previous || row.Id.Length == 0 || !seen.Add(row.Id)
                || row.Type is not ("status" or "handoff" or "dispatch" or "question")
                || row.To.Length == 0 || row.From == row.To) continue;
            const string prefix = "orca_session_id:";
            string marker;
            bool suffix;
            if (!string.IsNullOrEmpty(row.Pane)) (marker, suffix) = (":" + row.Pane, true);
            else if (row.From.StartsWith(prefix, StringComparison.Ordinal) && row.From.Length > prefix.Length)
                (marker, suffix) = ($":structured-agent-session-{row.From[prefix.Length..]}:", false);
            else continue;
            var senders = sessions.Where(session => session.HostedByOrca && (suffix
                ? session.Id.EndsWith(marker, StringComparison.Ordinal)
                : session.Id.Contains(marker, StringComparison.Ordinal))).Take(2).ToArray();
            if (senders.Length == 1) events.Add(new(row.Id, senders[0].Id, row.Type));
        }
        return events;
    }
}

internal static class JsonFields
{
    public static JsonElement? Field(this JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : null;

    public static string? Text(this JsonElement element, string name) =>
        element.Field(name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    public static bool? Flag(this JsonElement element, string name) =>
        element.Field(name)?.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null };
}
