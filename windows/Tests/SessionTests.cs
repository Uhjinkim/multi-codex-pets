using System.Text.Json;
using Microsoft.Data.Sqlite;
using MultiCodexPets.Core;

namespace MultiCodexPets.Tests;

public sealed class SessionTests : IDisposable
{
    private readonly string home = Directory.CreateTempSubdirectory("pets").FullName;
    public void Dispose() => Directory.Delete(home, true);

    private static DetectedAgentSession Process(int pid, AgentKind agent) => new($"process:{pid}", agent, pid);
    private static DetectedAgentSession Session(AgentActivity activity, string id = "a") => new(id, AgentKind.Codex, Activity: activity);

    private string Write(string path, string text)
    {
        var file = Path.Combine(home, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        return file;
    }

    private void Database(string path, string sql)
    {
        var file = Path.Combine(home, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var connection = new SqliteConnection($"Data Source={file};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    [Fact]
    public void WindowsProcessesAreClassifiedAndLaunchersExcluded()
    {
        const string local = @"C:\Users\me\AppData\Local\";
        var sessions = DetectedAgentSession.FromProcesses([
            new(10, 1, local + @"Programs\Orca\Orca.exe"),
            new(11, 10, @"C:\Windows\System32\cmd.exe"),
            new(12, 11, @"C:\Users\me\.local\bin\claude.exe"),
            new(13, 1, local + @"AnthropicClaude\app-1.0\claude.exe"),
            new(14, 1, @"C:\Program Files\WindowsApps\Claude_1.1_x64__pzs8sxrjxfjjc\app\Claude.exe"),
            new(15, 1, "codex.exe"),
            new(16, 1, @"C:\nodejs\node.exe"),
            new(17, 1, @"C:\nodejs\node.exe"),
            new(18, 1, local + @"Programs\Antigravity\Antigravity.exe"),
            new(19, 18, local + @"Programs\Antigravity\Antigravity.exe"),
            new(20, 1, local + @"Programs\Windsurf\language_server_windows_x64.exe"),
            new(21, 22, "codex.exe"), new(22, 21, "cmd.exe"),
        ], new HashSet<int> { 16 });
        Assert.Equal([15, 21, 16, 12, 18], sessions.Select(session => session.Pid!.Value));
        Assert.Equal([12], sessions.Where(session => session.HostedByOrca).Select(session => session.Pid!.Value));
    }

    [Fact]
    public void ClaudeTitleAndStateMatchOnlyTheLivePid()
    {
        Write(".claude/sessions/42.json", """{"pid":42,"sessionId":"chat-a","name":"Fix login","status":"idle"}""");
        var loader = new AgentSessionMetadata(home, Path.Combine(home, ".claude"));
        Assert.Equal([42], loader.ClaudePids());
        var sessions = loader.Enrich([Process(42, AgentKind.Claude), Process(43, AgentKind.Claude)]);
        Assert.Equal(("claude:chat-a", "Fix login", AgentActivity.Waiting),
            sessions.Where(session => session.Pid == 42).Select(session => (session.Id, session.Title!, session.Activity)).Single());
        Assert.False(sessions.Single(session => session.Pid == 43).HasConversationIdentity);
        Assert.Single(loader.Diagnostics);
        Write(".claude/sessions/42.json", """{"pid":99,"sessionId":"wrong"}""");
        Assert.False(loader.Enrich([Process(42, AgentKind.Claude)]).Single().HasConversationIdentity);
    }

    [Fact]
    public void CodexThreadsMatchVerbatimWindowsPathsInTheNewestDatabase()
    {
        var first = Write(".codex/sessions/a.jsonl", """{"type":"event_msg","payload":{"type":"task_started"}}""" + "\n");
        var second = Write(".codex/sessions/b.jsonl", """{"type":"event_msg","payload":{"type":"task_complete"}}""" + "\n");
        Database(".codex/state_5.sqlite", "CREATE TABLE threads (id TEXT, title TEXT, rollout_path TEXT); INSERT INTO threads VALUES ('old','Old','x')");
        Database(".codex/state_10.sqlite", $"""
            CREATE TABLE threads (id TEXT, title TEXT, name TEXT, rollout_path TEXT);
            INSERT INTO threads VALUES ('a','First','Renamed','\\?\{first.Replace('/', '\\').ToUpperInvariant()}');
            INSERT INTO threads VALUES ('b','Second','','{second}');
            """);
        var sessions = new AgentSessionMetadata(home).Enrich([Process(7, AgentKind.Codex)], new Dictionary<int, List<string>> { [7] = [first, second] });
        Assert.Equal([("codex:a", "Renamed", AgentActivity.Running), ("codex:b", "Second", AgentActivity.Completed)],
            sessions.Select(session => (session.Id, session.Title!, session.Activity)));
        Assert.Null(new AgentSessionMetadata(home).Enrich([Process(8, AgentKind.Codex)]).Single().Title);
    }

    [Fact]
    public void CodexLifecycleSurvivesLongLinesAppendsAndTruncation()
    {
        const string started = """{"type":"event_msg","payload":{"type":"task_started"}}""" + "\n";
        const string complete = """{"type":"event_msg","payload":{"type":"task_complete"}}""" + "\n";
        var log = Write("log.jsonl", started + new string('x', 400_000) + "\n");
        var reader = new CodexActivityReader();
        Assert.Equal(AgentActivity.Running, reader.Activity(log));
        File.AppendAllText(log, complete[..20]);
        Assert.Equal(AgentActivity.Running, reader.Activity(log));
        File.AppendAllText(log, complete[20..]);
        Assert.Equal(AgentActivity.Completed, reader.Activity(log));
        File.WriteAllText(log, "{}\n");
        Assert.Equal(AgentActivity.Unknown, reader.Activity(log));
    }

    [Fact]
    public void AntigravityExcludesIdleAndDuplicateConversations()
    {
        Database(".gemini/antigravity/conversation_summaries.db", """
            CREATE TABLE conversation_summaries (conversation_id TEXT, title TEXT, status TEXT, killed INTEGER, not_fully_idle INTEGER);
            INSERT INTO conversation_summaries VALUES ('a','Build UI','CASCADE_RUN_STATUS_RUNNING',0,1),
              ('old','Old','CASCADE_RUN_STATUS_IDLE',0,0), ('dead','Stopped','CASCADE_RUN_STATUS_RUNNING',1,1);
            """);
        var session = Assert.Single(new AgentSessionMetadata(home).Enrich([Process(1, AgentKind.Antigravity), Process(2, AgentKind.Antigravity)]));
        Assert.Equal(("Build UI", AgentActivity.Running), (session.Title, session.Activity));
    }

    private static DetectedAgentSession Orca(string fields) => AgentSessionMetadata.OrcaSessions(
        $$$"""{"ok":true,"result":{"worktrees":[{"worktreeId":"w","agents":[{"paneKey":"p","agentType":"codex",{{{fields}}}}]}]}}""")!.Single();

    [Theory]
    [InlineData("\"activity\":{\"status\":\"needs-approval\"}", AgentActivity.Approval)]
    [InlineData("\"state\":\"working\",\"activity\":{\"status\":\"monitoring\"}", AgentActivity.Monitoring)]
    [InlineData("\"state\":\"working\",\"workingMode\":\"monitoring\"", AgentActivity.Monitoring)]
    [InlineData("\"state\":\"done\",\"mainAgent\":{\"outcome\":\"failure\"}", AgentActivity.Failed)]
    [InlineData("\"state\":\"done\",\"mainAgent\":{\"outcome\":\"cancellation\"}", AgentActivity.Interrupted)]
    [InlineData("\"state\":\"done\",\"interrupted\":true", AgentActivity.Interrupted)]
    [InlineData("\"state\":\"done\"", AgentActivity.Completed)]
    [InlineData("\"activity\":{\"status\":\"future-state\"}", AgentActivity.Unknown)]
    public void OrcaStatesAreMapped(string fields, AgentActivity expected)
    {
        Assert.Equal(expected, Orca(fields).Activity);
        Assert.Equal(("orca:w:p", AgentKind.Orca), (Orca(fields).Id, Orca(fields).Kind));
        Assert.Null(AgentSessionMetadata.OrcaSessions("""{"ok":false}"""));
    }

    [Fact]
    public void RoutingDistributesAndKeepsMissingAssignmentsIdle()
    {
        DetectedAgentSession[] sessions = [new("codex:a", AgentKind.Codex), new("claude:b", AgentKind.Claude)];
        string[] Ids(SessionRouting routing) => [.. routing.Resolve(["one", "two", "three"], sessions).Select(session => session?.Id ?? "-")];
        Assert.Equal(["codex:a", "claude:b", "codex:a"], Ids(new()));
        Assert.Equal(["-", "-", "-"], Ids(new() { Mode = RoutingMode.Single, SingleSessionId = "gone" }));
        Assert.Equal(["-", "claude:b", "codex:a"], Ids(new() { Mode = RoutingMode.PerPet, SessionIdsByPet = { ["one"] = "idle", ["three"] = "codex:a" } }));
    }

    [Fact]
    public void OnlyKnownChangesOfTheSameSessionNotify()
    {
        var tracker = new SessionStateChangeTracker();
        List<string> Change(AgentActivity activity, string id = "a", bool enabled = true) =>
            tracker.ChangedPets(new Dictionary<string, DetectedAgentSession> { ["pet"] = Session(activity, id) }, enabled);
        Assert.Empty(Change(AgentActivity.Running));
        Assert.Empty(Change(AgentActivity.Running));
        Assert.Empty(Change(AgentActivity.Unknown));
        Assert.Equal(["pet"], Change(AgentActivity.Completed));
        Assert.Empty(Change(AgentActivity.Failed, "b"));
        Assert.Empty(Change(AgentActivity.Running, "b", enabled: false));
        Assert.Empty(Change(AgentActivity.Completed, "b"));
    }

    [Fact]
    public void CooldownIsPerPetAndState()
    {
        var policy = new SessionNotificationPolicy();
        HashSet<AgentActivity> allowed = [AgentActivity.Completed, AgentActivity.Failed];
        var now = DateTime.UtcNow;
        Assert.True(policy.ShouldNotify("a", AgentActivity.Completed, allowed, 5, now));
        Assert.False(policy.ShouldNotify("a", AgentActivity.Completed, allowed, 5, now.AddSeconds(4)));
        Assert.True(policy.ShouldNotify("a", AgentActivity.Failed, allowed, 5, now));
        Assert.True(policy.ShouldNotify("b", AgentActivity.Completed, allowed, 5, now));
        Assert.True(policy.ShouldNotify("a", AgentActivity.Completed, allowed, 5, now.AddSeconds(5)));
        Assert.False(policy.ShouldNotify("a", AgentActivity.Running, allowed, 5, now));
    }

    private static string Inbox(params object[] rows) => JsonSerializer.Serialize(new { ok = true, result = new { messages = rows } });
    private static object Row(int sequence, string type = "status", string from = "orca_session_id:cat", string to = "run:x", string? pane = null) =>
        new { id = $"m{sequence}", sequence, type, from_handle = from, to_handle = to, sender_pane_key = pane };

    [Fact]
    public void OrcaMessagesNeedABaselineAndAnExactSender()
    {
        DetectedAgentSession sender = new("orca:w:structured-agent-session-cat:c", AgentKind.Codex, HostedByOrca: true);
        var tracker = new OrcaMessageTracker();
        Assert.Empty(tracker.Observe(Inbox(Row(1)), [sender])!);
        var batch = Inbox(Row(5, "worker_done"), Row(4, "heartbeat"), Row(3, "handoff"), Row(2), Row(2), Row(1));
        Assert.Equal(["m2", "m3"], tracker.Observe(batch, [sender])!.Select(message => message.Id));
        Assert.Empty(tracker.Observe(batch, [sender])!);
        Assert.Empty(tracker.Observe(Inbox(Row(6, from: "orca_session_id:ca"), Row(7, from: "term_1"), Row(8, to: "orca_session_id:cat")), [sender])!);
        Assert.Single(tracker.Observe(Inbox(Row(9, from: "term_1", pane: "structured-agent-session-cat:c")), [sender])!);
        Assert.Empty(tracker.Observe(Inbox(Row(10)), [sender, sender with { Id = "orca:v:structured-agent-session-cat:c" }])!);
        Assert.Null(tracker.Observe(null, [sender]));
        Assert.Empty(tracker.Observe(Inbox(Row(11)), [sender])!);
        Assert.Null(tracker.Observe("bad", [sender]));
    }
}
