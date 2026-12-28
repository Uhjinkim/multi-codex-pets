namespace MultiCodexPets.Core;

public enum AnimationState { Idle, RunningRight, RunningLeft, Waving, Jumping, Failed, Waiting, Running, Review }

public readonly record struct AnimationFrame(int Row, int Column, int DurationMs = 0);

public static class AnimationTimeline
{
    public static string DisplayName(this AnimationState state) => state switch
    {
        AnimationState.RunningRight => "Running Right",
        AnimationState.RunningLeft => "Running Left",
        _ => state.ToString(),
    };

    public static bool AllowsCursorTracking(this AnimationState state) =>
        state is AnimationState.Idle or AnimationState.Waiting or AnimationState.Waving;

    public static AnimationFrame[] Frames(AnimationState state, bool reducedMotion = false)
    {
        var frames = state switch
        {
            AnimationState.Idle => new[] { 280, 110, 110, 140, 140, 320 }
                .Select((duration, column) => new AnimationFrame(0, column, duration)).ToArray(),
            AnimationState.RunningRight => Row(1, 8, 120, 220),
            AnimationState.RunningLeft => Row(2, 8, 120, 220),
            AnimationState.Waving => Row(3, 4, 140, 280),
            AnimationState.Jumping => Row(4, 5, 140, 280),
            AnimationState.Failed => Row(5, 8, 140, 240),
            AnimationState.Waiting => Row(6, 6, 150, 260),
            AnimationState.Running => Row(7, 6, 120, 220),
            _ => Row(8, 6, 150, 280),
        };
        return reducedMotion ? frames[..1] : frames;
    }

    private static AnimationFrame[] Row(int row, int count, int duration, int final) =>
        Enumerable.Range(0, count)
            .Select(column => new AnimationFrame(row, column, column == count - 1 ? final : duration)).ToArray();
}
