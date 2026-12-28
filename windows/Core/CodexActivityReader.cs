using System.Text.Json;

namespace MultiCodexPets.Core;

/// <summary>Reads only appended bytes. Call from one thread at a time.</summary>
public sealed class CodexActivityReader
{
    private const int Limit = 65_536;

    private sealed class Cursor
    {
        public required DateTime Created;
        public long Offset;
        public readonly List<byte> Pending = [];
        public bool Dropping;
        public AgentActivity Activity = AgentActivity.Unknown;
    }

    private Dictionary<string, Cursor> cursors = [];

    public void Retain(IReadOnlySet<string> paths) =>
        cursors = cursors.Where(item => paths.Contains(item.Key)).ToDictionary();

    public AgentActivity Activity(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var created = File.GetCreationTimeUtc(path);
            var end = file.Length;
            if (!cursors.TryGetValue(path, out var cursor) || cursor.Created != created || cursor.Offset > end)
                cursors[path] = cursor = new Cursor { Created = created };
            file.Position = cursor.Offset;
            var buffer = new byte[Limit];
            while (cursor.Offset < end)
            {
                var count = file.Read(buffer, 0, (int)Math.Min(Limit, end - cursor.Offset));
                if (count == 0) break;
                cursor.Offset += count;
                var chunk = buffer.AsSpan(0, count);
                while (chunk.IndexOf((byte)'\n') is >= 0 and var newline)
                {
                    if (!cursor.Dropping && cursor.Pending.Count + newline <= Limit)
                    {
                        cursor.Pending.AddRange(chunk[..newline]);
                        cursor.Activity = Lifecycle(cursor.Pending.ToArray()) ?? cursor.Activity;
                    }
                    cursor.Pending.Clear();
                    cursor.Dropping = false;
                    chunk = chunk[(newline + 1)..];
                }
                // Lifecycle events are short; skip oversized message and tool-output lines.
                if (cursor.Dropping || cursor.Pending.Count + chunk.Length > Limit)
                {
                    cursor.Pending.Clear();
                    cursor.Dropping = true;
                }
                else cursor.Pending.AddRange(chunk);
            }
            return cursor.Activity;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            cursors.Remove(path);
            return AgentActivity.Unknown;
        }
    }

    private static AgentActivity? Lifecycle(byte[] line)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            if (document.RootElement.Text("type") != "event_msg") return null;
            return document.RootElement.Field("payload")?.Text("type") switch
            {
                "task_started" or "turn_started" => AgentActivity.Running,
                "task_complete" or "task_completed" or "turn_completed" => AgentActivity.Completed,
                "turn_aborted" => AgentActivity.Waiting,
                "approval_request" or "request_approval" or "exec_approval_request" or "apply_patch_approval_request"
                    => AgentActivity.Approval,
                _ => null,
            };
        }
        catch (JsonException) { return null; }
    }
}
