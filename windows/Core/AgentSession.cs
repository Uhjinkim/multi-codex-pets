namespace MultiCodexPets.Core;

public enum AgentKind { Codex, Claude, Orca, Antigravity }

public enum AgentActivity
{
    Running, Monitoring, Interrupted, Unverified, Approval, Waiting, Completed, Failed, Unknown,
}

public static class AgentActivities
{
    /// <summary>Localization key, also stored in .sound-roles.json, which the macOS app shares.</summary>
    public static string Raw(this AgentActivity activity) => activity switch
    {
        AgentActivity.Running => "Generating",
        AgentActivity.Monitoring => "Monitoring Background Tasks",
        AgentActivity.Interrupted => "Interrupted",
        AgentActivity.Unverified => "Status Unverified",
        AgentActivity.Approval => "Awaiting Approval",
        AgentActivity.Waiting => "Waiting for Input",
        AgentActivity.Completed => "Completed",
        AgentActivity.Failed => "Failed",
        _ => "Status Unknown",
    };

    public static AnimationState DefaultAnimation(this AgentActivity activity) => activity switch
    {
        AgentActivity.Running => AnimationState.Running,
        AgentActivity.Monitoring or AgentActivity.Approval => AnimationState.Review,
        AgentActivity.Interrupted or AgentActivity.Waiting => AnimationState.Waiting,
        AgentActivity.Completed => AnimationState.Waving,
        AgentActivity.Failed => AnimationState.Failed,
        _ => AnimationState.Idle,
    };
}

public sealed record ProcessEntry(int Pid, int ParentPid, string Path);

public sealed record DetectedAgentSession(
    string Id, AgentKind Agent, int? Pid = null, bool HostedByOrca = false,
    string? Title = null, AgentActivity Activity = AgentActivity.Unknown, string? RawActivity = null)
{
    public string? Title { get; init; } = string.IsNullOrWhiteSpace(Title) ? null : Title.Trim();
    public bool HasConversationIdentity => !Id.StartsWith("process:", StringComparison.Ordinal);
    public AgentKind Kind => HostedByOrca ? AgentKind.Orca : Agent;

    /// <param name="claudePids">Live PIDs that own a Claude session file, which identifies npm installs run by node.</param>
    public static List<DetectedAgentSession> FromProcesses(
        IReadOnlyList<ProcessEntry> processes, IReadOnlySet<int> claudePids)
    {
        var parents = processes.GroupBy(entry => entry.Pid).ToDictionary(group => group.Key, group => group.First());
        var orca = processes.Where(entry => Name(entry) is "orca" or "orca-terminal-host" or "orca agents")
            .Select(entry => entry.Pid).ToHashSet();
        List<DetectedAgentSession> found = [];
        foreach (var process in processes)
        {
            if (Provider(process, claudePids) is not { } agent) continue;
            // Electron helpers share the main executable's name.
            if (agent == AgentKind.Antigravity && parents.TryGetValue(process.ParentPid, out var owner)
                && Provider(owner, claudePids) == agent) continue;
            var hosted = false;
            HashSet<int> visited = [process.Pid];
            for (var ancestor = process.ParentPid; ancestor > 0 && visited.Add(ancestor);)
            {
                if (orca.Contains(ancestor)) { hosted = true; break; }
                ancestor = parents.TryGetValue(ancestor, out var parent) ? parent.ParentPid : 0;
            }
            found.Add(new($"process:{process.Pid}", agent, process.Pid, hosted));
        }
        return [.. found.OrderBy(session => session.Kind).ThenBy(session => session.Pid)];
    }

    private static string Name(ProcessEntry entry)
    {
        var name = entry.Path[(entry.Path.LastIndexOfAny(['\\', '/']) + 1)..].ToLowerInvariant();
        return name.EndsWith(".exe", StringComparison.Ordinal) ? name[..^4] : name;
    }

    private static AgentKind? Provider(ProcessEntry entry, IReadOnlySet<int> claudePids)
    {
        var path = entry.Path.ToLowerInvariant();
        switch (Name(entry))
        {
            // The desktop shells are launchers, not conversations.
            case "codex": return path.Contains(@"\windowsapps\") && path.EndsWith(@"\app\codex.exe") ? null : AgentKind.Codex;
            case "claude": return path.Contains(@"\windowsapps\") || path.Contains(@"\anthropicclaude\") ? null : AgentKind.Claude;
            case "node" or "bun": return claudePids.Contains(entry.Pid) ? AgentKind.Claude : null;
            case "antigravity" or "antigravity ide": return AgentKind.Antigravity;
            case var name when name.StartsWith("language_server") && path.Contains("antigravity"): return AgentKind.Antigravity;
            default: return null;
        }
    }
}

public enum RoutingMode { Automatic, Single, PerPet }

/// <summary>Stores provider conversation identities, never a process-only PID assignment.</summary>
public sealed record SessionRouting
{
    public RoutingMode Mode { get; init; }
    public string? SingleSessionId { get; init; }
    public Dictionary<string, string> SessionIdsByPet { get; init; } = [];

    public DetectedAgentSession?[] Resolve(IReadOnlyList<string> pets, IReadOnlyList<DetectedAgentSession> sessions)
    {
        var kinds = Enum.GetValues<AgentKind>().Where(kind => sessions.Any(session => session.Kind == kind)).ToArray();
        return [.. pets.Select((pet, index) =>
        {
            var id = Mode == RoutingMode.Single ? SingleSessionId : null;
            if (Mode == RoutingMode.Automatic || (Mode == RoutingMode.PerPet && !SessionIdsByPet.TryGetValue(pet, out id)))
                return kinds.Length == 0 ? null : sessions.First(session => session.Kind == kinds[index % kinds.Length]);
            return sessions.FirstOrDefault(session => session.Id == id);
        })];
    }
}
