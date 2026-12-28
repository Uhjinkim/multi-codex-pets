namespace MultiCodexPets.Core;

// shortcut: detects shake motion only; Windows has no public "find my cursor" event to use instead.
public sealed class CursorShakeTracker
{
    private PetPoint? reference;
    private PetPoint direction;
    private readonly List<double> reversals = [];
    private double? lastUpdate;
    private double lookUntil = double.NegativeInfinity;

    public void Reset()
    {
        reference = null;
        direction = default;
        reversals.Clear();
        lastUpdate = null;
        lookUntil = double.NegativeInfinity;
    }

    public bool Update(PetPoint point, double now)
    {
        if (!double.IsFinite(point.X) || !double.IsFinite(point.Y) || !double.IsFinite(now))
        {
            Reset();
            return false;
        }
        if (lastUpdate is { } last && (now < last || now - last > 0.25)) Reset();
        lastUpdate = now;
        if (reference is not { } origin)
        {
            reference = point;
            return false;
        }
        var delta = new PetPoint(point.X - origin.X, point.Y - origin.Y);
        var distance = point.DistanceTo(origin);
        if (distance > 400)
        {
            Reset();
            reference = point;
            lastUpdate = now;
            return false;
        }
        if (distance >= 24)
        {
            if (delta.X * direction.X + delta.Y * direction.Y < 0)
            {
                reversals.RemoveAll(time => now - time > 0.6);
                reversals.Add(now);
                if (reversals.Count >= 3)
                {
                    lookUntil = now + 2;
                    reversals.Clear();
                }
            }
            direction = delta;
            reference = point;
        }
        return now < lookUntil;
    }
}

public sealed class DragDirectionTracker(double startX)
{
    private double referenceX = startX;
    public AnimationState? State { get; private set; }

    public AnimationState? Update(double x)
    {
        if (!double.IsFinite(x)) return State;
        var distance = x - referenceX;
        if (distance > 4) { State = AnimationState.RunningRight; referenceX = x; }
        else if (distance < -4) { State = AnimationState.RunningLeft; referenceX = x; }
        else if (State == AnimationState.RunningRight) referenceX = Math.Max(referenceX, x);
        else if (State == AnimationState.RunningLeft) referenceX = Math.Min(referenceX, x);
        return State;
    }
}

public sealed class SessionNotificationPolicy
{
    private readonly Dictionary<(string Pet, string Key), DateTime> lastPlayed = [];

    public void Reset() => lastPlayed.Clear();

    public bool ShouldNotify(string petId, AgentActivity activity, IReadOnlySet<AgentActivity> allowed,
        double cooldown, DateTime? now = null) =>
        activity != AgentActivity.Unknown && allowed.Contains(activity)
        && ShouldNotify(petId, activity.Raw(), cooldown, now);

    public bool ShouldNotify(string petId, string key, double cooldown, DateTime? now = null)
    {
        var time = now ?? DateTime.UtcNow;
        if (lastPlayed.TryGetValue((petId, key), out var last))
        {
            var elapsed = (time - last).TotalSeconds;
            if (elapsed >= 0 && elapsed < Math.Max(0, cooldown)) return false;
        }
        lastPlayed[(petId, key)] = time;
        return true;
    }
}

public sealed class SessionStateChangeTracker
{
    private Dictionary<string, (string Session, AgentActivity Activity)> previous = [];

    public void Reset() => previous.Clear();

    public List<string> ChangedPets(IReadOnlyDictionary<string, DetectedAgentSession> assignments, bool enabled)
    {
        if (!enabled)
        {
            Reset();
            return [];
        }
        Dictionary<string, (string, AgentActivity)> next = [];
        List<string> changed = [];
        foreach (var (pet, session) in assignments)
        {
            var activity = session.Activity;
            if (previous.TryGetValue(pet, out var old) && old.Session == session.Id)
            {
                if (activity == AgentActivity.Unknown) activity = old.Activity;
                else if (old.Activity != AgentActivity.Unknown && old.Activity != activity) changed.Add(pet);
            }
            next[pet] = (session.Id, activity);
        }
        previous = next;
        changed.Sort(StringComparer.Ordinal);
        return changed;
    }
}
