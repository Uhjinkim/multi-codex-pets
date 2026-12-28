using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Threading;
using MultiCodexPets.Core;

namespace MultiCodexPets;

/// <param name="Sessions">Null when processes cannot be inspected.</param>
internal sealed record SessionScan(
    List<DetectedAgentSession>? Sessions, List<string> Diagnostics, List<OrcaMessageEvent> Messages);

internal sealed class SessionMonitor
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly AgentSessionMetadata metadata = new();
    private readonly OrcaMessageTracker messages = new();
    private bool polling, resetMessages;
    private int generation;
    // Scan state; only touched by the single running scan.
    private HashSet<string> openRollouts = [];
    private HashSet<int> codexPids = [];
    private DateTime nextFullScan;

    public event Action<SessionScan>? Updated;

    public bool ObservesMessages
    {
        get;
        set { if (field != value) { field = value; ResetMessageBaseline(); } }
    }

    public SessionMonitor() => timer.Tick += (_, _) => Refresh();

    public void ResetMessageBaseline()
    {
        generation++;
        resetMessages = true;
    }

    public void Start()
    {
        if (timer.IsEnabled) return;
        timer.Start();
        Refresh();
    }

    public void Stop() => timer.Stop();

    public async void Refresh()
    {
        if (polling) return;
        polling = true;
        var (observes, reset, started) = (ObservesMessages, resetMessages, generation);
        resetMessages = false;
        SessionScan scan;
        try { scan = await Task.Run(() => Scan(observes, reset)); }
        catch (Exception error)
        {
            // Provider files change outside our control; a failed scan must not end the app.
            Trace.WriteLine(error);
            scan = new(null, ["Process inspection is unavailable."], []);
        }
        finally { polling = false; }
        if (timer.IsEnabled) Updated?.Invoke(started == generation ? scan : scan with { Messages = [] });
    }

    private SessionScan Scan(bool observes, bool reset)
    {
        if (reset) messages.Reset();
        if (Native.Processes() is not { } processes) return new(null, ["Process inspection is unavailable."], []);
        var detected = DetectedAgentSession.FromProcesses(processes, metadata.ClaudePids());
        var pids = detected.Where(session => session.Agent == AgentKind.Codex).Select(session => session.Pid!.Value).ToHashSet();
        var sessions = metadata.Enrich(detected, pids.Count == 0 ? [] : OpenRollouts(pids));
        var diagnostics = metadata.Diagnostics.ToHashSet();
        List<OrcaMessageEvent> events = [];
        if (AgentApps.OrcaCli(processes) is { } cli && Run(cli, "worktree", "ps", "--json") is { } listing
            && AgentSessionMetadata.OrcaSessions(listing) is { } orca)
        {
            // Orca's pane identities are more precise than a shared provider process.
            if (orca.Count > 0) sessions.RemoveAll(session => session.HostedByOrca);
            sessions.AddRange(orca);
            if (!observes || orca.Count == 0) messages.Reset();
            // shortcut: inspects the latest 200 records; use a cursor API if bursts exceed one scan.
            else if (messages.Observe(Run(cli, "orchestration", "inbox", "--limit", "200", "--full", "--json"), orca) is { } found) events = found;
            else diagnostics.Add("Orca message history is unavailable. Message alerts will resume from a fresh baseline.");
        }
        else
        {
            messages.Reset();
            if (processes.Any(process => Path.GetFileName(process.Path).Equals("Orca.exe", StringComparison.OrdinalIgnoreCase)))
                diagnostics.Add("Orca session API is unavailable. Check the running app and CLI access.");
        }
        return new(sessions, [.. diagnostics.Order(StringComparer.Ordinal)], events);
    }

    /// <summary>Finds which Codex process has which rollout log open.</summary>
    private Dictionary<int, List<string>> OpenRollouts(HashSet<int> pids)
    {
        var root = Path.Combine(PetPackageLoader.DefaultCodexHome(), "sessions");
        var now = DateTime.Now;
        // New logs appear in today's folder at once; resumed older logs are found by the slower full scan.
        var full = now >= nextFullScan || !pids.SetEquals(codexPids);
        IEnumerable<string> Logs(string folder, SearchOption option) =>
            Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.jsonl", option) : [];
        HashSet<string> candidates = [.. openRollouts];
        try
        {
            if (full) candidates.UnionWith(Logs(root, SearchOption.AllDirectories));
            else foreach (var day in new[] { now, now.AddDays(-1) })
                candidates.UnionWith(Logs(Path.Combine(root, $"{day:yyyy}", $"{day:MM}", $"{day:dd}"), SearchOption.TopDirectoryOnly));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        if (full) nextFullScan = now.AddSeconds(10);
        codexPids = pids;
        Dictionary<int, List<string>> files = [];
        openRollouts = [];
        foreach (var path in candidates)
            foreach (var pid in Native.ProcessesUsing(path).Where(pids.Contains))
            {
                openRollouts.Add(path);
                if (!files.TryGetValue(pid, out var paths)) files[pid] = paths = [];
                paths.Add(path);
            }
        return files;
    }

    private static string? Run(string executable, params string[] arguments)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(executable, arguments)
            {
                CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
            })!;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            try
            {
                process.ErrorDataReceived += (_, _) => { };
                process.BeginErrorReadLine();
                var output = process.StandardOutput.ReadToEndAsync(timeout.Token).GetAwaiter().GetResult();
                process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult();
                return process.ExitCode == 0 ? output : null;
            }
            finally { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        }
        catch (Exception error) when (error is OperationCanceledException or IOException or InvalidOperationException
            or System.ComponentModel.Win32Exception or AggregateException) { return null; }
    }
}
