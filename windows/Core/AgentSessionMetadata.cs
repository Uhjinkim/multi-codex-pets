using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace MultiCodexPets.Core;

/// <summary>Reads session metadata only. Provider files are never changed.</summary>
public sealed class AgentSessionMetadata(string? home = null, string? claudeHome = null)
{
    private readonly string home = home ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private readonly CodexActivityReader codexActivity = new();
    public List<string> Diagnostics { get; } = [];

    private string ClaudeSessions => Path.Combine(
        claudeHome ?? NonEmpty(Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR")) ?? Path.Combine(home, ".claude"),
        "sessions");

    public HashSet<int> ClaudePids()
    {
        try
        {
            return [.. Directory.EnumerateFiles(ClaudeSessions, "*.json")
                .Select(file => int.TryParse(Path.GetFileNameWithoutExtension(file), out var pid) ? pid : 0)];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return []; }
    }

    public List<DetectedAgentSession> Enrich(
        IEnumerable<DetectedAgentSession> processes, IReadOnlyDictionary<int, List<string>>? openFiles = null)
    {
        Diagnostics.Clear();
        codexActivity.Retain(openFiles?.Values.SelectMany(paths => paths).ToHashSet() ?? []);
        List<DetectedAgentSession> result = [];
        HashSet<string> seen = [];
        foreach (var process in processes)
        {
            var sessions = process.Agent switch
            {
                AgentKind.Claude => Claude(process),
                AgentKind.Codex => Codex(process, openFiles?.GetValueOrDefault(process.Pid ?? -1) ?? []),
                AgentKind.Antigravity => Antigravity(process),
                _ => [],
            };
            result.AddRange((sessions.Count == 0 ? [process] : sessions).Where(session => seen.Add(session.Id)));
        }
        return [.. result.OrderBy(session => session.Kind.ToString(), StringComparer.Ordinal)
            .ThenBy(session => session.Activity)
            .ThenBy(session => session.Title ?? "", StringComparer.CurrentCultureIgnoreCase)];
    }

    private List<DetectedAgentSession> Claude(DetectedAgentSession process)
    {
        try
        {
            using var document = JsonDocument.Parse(ReadShared(Path.Combine(ClaudeSessions, $"{process.Pid}.json")));
            var json = document.RootElement;
            if (json.Field("pid") is { ValueKind: JsonValueKind.Number } pid && pid.TryGetInt32(out var value)
                && value == process.Pid && json.Text("sessionId") is { } id)
                return [process with
                {
                    Id = $"claude:{id}", Title = Clean(json.Text("name")),
                    Activity = Activity(json.Text("status")), RawActivity = json.Text("status"),
                }];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        Diagnostics.Add("Claude session metadata is unavailable for some processes.");
        return [];
    }

    private List<DetectedAgentSession> Codex(DetectedAgentSession process, List<string> paths)
    {
        List<DetectedAgentSession> sessions = [];
        // The open rollout is evidence of association; recency alone never assigns a title to a PID.
        foreach (var path in paths.Distinct())
        {
            var normalized = path.Replace('\\', '/');
            var split = normalized.LastIndexOf("/sessions/", StringComparison.OrdinalIgnoreCase);
            if (split < 0 || !normalized.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase)) continue;
            List<string[]> rows = [];
            foreach (var database in CodexDatabases(path[..split]))
            {
                // Codex may store verbatim (\\?\) or differently cased Windows paths.
                const string where = @"FROM threads WHERE replace(replace(rollout_path, '\\?\', ''), '\', '/') = $path COLLATE NOCASE LIMIT 1";
                rows = Query(database, $"SELECT id, COALESCE(NULLIF(name, ''), title) {where}", normalized);
                if (rows.Count == 0) rows = Query(database, $"SELECT id, title {where}", normalized);
                if (rows.Count > 0) break;
            }
            if (rows.Count == 0)
            {
                Diagnostics.Add("Codex title database is unavailable or its schema has changed.");
                continue;
            }
            sessions.Add(process with
            {
                Id = $"codex:{rows[0][0]}", Title = Clean(rows[0][1]), Activity = codexActivity.Activity(path),
            });
        }
        return sessions;
    }

    private static IEnumerable<string> CodexDatabases(string directory)
    {
        try
        {
            return [.. Directory.EnumerateFiles(directory, "state_*.sqlite")
                .Select(file => (file, version: int.TryParse(Path.GetFileNameWithoutExtension(file)[6..], out var number) ? number : -1))
                .Where(item => item.version >= 0).OrderByDescending(item => item.version).Select(item => item.file)];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return []; }
    }

    private List<DetectedAgentSession> Antigravity(DetectedAgentSession process) =>
        [.. Query(Path.Combine(home, ".gemini", "antigravity", "conversation_summaries.db"),
            "SELECT conversation_id, title, status FROM conversation_summaries WHERE killed = 0 AND not_fully_idle = 1")
            .Select(row => process with
            {
                Id = $"antigravity:{row[0]}", Title = Clean(row[1]), Activity = Activity(row[2]), RawActivity = row[2],
            })];

    public static List<DetectedAgentSession>? OrcaSessions(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.Flag("ok") != true
                || root.Field("result")?.Field("worktrees") is not { ValueKind: JsonValueKind.Array } workspaces) return null;
            List<DetectedAgentSession> sessions = [];
            foreach (var workspace in workspaces.EnumerateArray())
            {
                if (workspace.Flag("isArchived") == true || workspace.Text("worktreeId") is not { } workspaceId
                    || workspace.Field("agents") is not { ValueKind: JsonValueKind.Array } agents) continue;
                foreach (var row in agents.EnumerateArray())
                {
                    if (row.Text("paneKey") is not { } pane || row.Text("agentType") is not { } provider) continue;
                    var kind = Enum.GetValues<AgentKind>().Cast<AgentKind?>()
                        .FirstOrDefault(value => string.Equals(value.ToString(), provider, StringComparison.OrdinalIgnoreCase));
                    var activity = row.Field("activity");
                    if (kind is null || activity?.Flag("listed") == false) continue;
                    var status = activity?.Text("status") ?? FallbackStatus(row);
                    sessions.Add(new($"orca:{workspaceId}:{pane}", kind.Value, HostedByOrca: true,
                        Title: row.Text("conversationName") ?? row.Text("displayName") ?? activity?.Text("title"),
                        Activity: Activity(status), RawActivity: status));
                }
            }
            return sessions;
        }
        catch (JsonException) { return null; }
    }

    private static string? FallbackStatus(JsonElement row) => row.Text("state") switch
    {
        "working" when row.Text("workingMode") == "monitoring" => "monitoring",
        "done" => row.Field("mainAgent")?.Text("outcome") switch
        {
            "failure" => "failed",
            "cancellation" => "interrupted",
            "unconfirmed" => "unconfirmed",
            _ => row.Flag("interrupted") == true ? "interrupted" : "done",
        },
        var state => state,
    };

    public static AgentActivity Activity(string? value) => value?.ToLowerInvariant() switch
    {
        "running" or "generating" or "working" or "busy" or "in_progress" or "thinking" or "tool_running"
            or "cascade_run_status_running" => AgentActivity.Running,
        "monitoring" => AgentActivity.Monitoring,
        "interrupted" => AgentActivity.Interrupted,
        "unconfirmed" or "unverifiable" => AgentActivity.Unverified,
        "approval" or "blocked" or "awaiting_approval" or "permission" or "permission_prompt" or "needs-approval"
            or "needs_approval" => AgentActivity.Approval,
        "idle" or "waiting" or "waiting_for_input" or "needs-input" or "needs_input"
            or "cascade_run_status_idle" => AgentActivity.Waiting,
        "completed" or "done" or "success" => AgentActivity.Completed,
        "error" or "failed" or "failure" => AgentActivity.Failed,
        _ => AgentActivity.Unknown,
    };

    private static string? Clean(string? value) => NonEmpty(value)?.Trim();
    private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static string ReadShared(string path)
    {
        using var reader = new StreamReader(new FileStream(
            path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return reader.ReadToEnd();
    }

    private static List<string[]> Query(string database, string sql, string? path = null)
    {
        List<string[]> rows = [];
        if (!File.Exists(database)) return rows;
        try
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = database, Mode = SqliteOpenMode.ReadOnly, Pooling = false, DefaultTimeout = 1,
            }.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            if (path is not null) command.Parameters.AddWithValue("$path", path);
            using var reader = command.ExecuteReader();
            while (reader.Read())
                rows.Add([.. Enumerable.Range(0, reader.FieldCount)
                    .Select(column => reader.IsDBNull(column) ? "" : Convert.ToString(reader.GetValue(column)) ?? "")]);
            return rows;
        }
        catch (SqliteException) { return []; }
    }
}
