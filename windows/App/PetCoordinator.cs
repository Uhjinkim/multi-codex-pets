using System.Diagnostics;
using System.Windows.Threading;
using Microsoft.Win32;
using MultiCodexPets.Core;

namespace MultiCodexPets;

/// <summary>Owns the pet windows, their placement, and walking.</summary>
internal sealed class PetCoordinator
{
    private sealed record Walk(PetPoint Target, double Speed, double RetargetAt)
    {
        public PetPoint VelocityFrom(PetPoint origin)
        {
            var distance = Math.Max(1, origin.DistanceTo(Target));
            return new((Target.X - origin.X) / distance * Speed, (Target.Y - origin.Y) / distance * Speed);
        }
    }

    private readonly AppSettings settings;
    private readonly Action<string> playClick;
    private readonly Dictionary<string, PetWindow> windows = [];
    private readonly Dictionary<string, Walk> walks = [];
    private readonly DispatcherTimer walkTimer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromSeconds(1 / 30.0) };
    private List<string> visible = [];
    private double lastTick;

    public event Action<string>? MenuRequested;

    public PetCoordinator(AppSettings settings, Action<string> playClick)
    {
        this.settings = settings;
        this.playClick = playClick;
        walkTimer.Tick += (_, _) => MoveWalkingPets();
        SystemEvents.DisplaySettingsChanged += DisplaysChanged;
    }

    public bool IsShowing => visible.Count > 0;
    private bool Walks => settings.Mode == BehaviorMode.Walking;
    private static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    /// <summary>Applies the saved preferences to every visible pet.</summary>
    public void Apply()
    {
        foreach (var window in windows.Values) Apply(window);
        UpdateWalkTimer();
    }

    private void Apply(PetWindow window)
    {
        var preference = settings.Pet(window.Pet.Id);
        window.SetScale(preference.ResolvedScale(settings.Scale));
        window.PositionLocked = preference.PositionLocked;
        window.Tracking = preference.CursorTracking ?? (settings.FollowsCursor ? CursorTracking.Always : CursorTracking.Off);
        window.SetLabel(preference.CustomName ?? window.Pet.DisplayName, preference.NameLabel);
    }

    public void Show(IReadOnlyList<PetPackage> pets)
    {
        foreach (var id in visible.Except(pets.Select(pet => pet.Id)).ToArray()) Close(id);
        visible = [];
        foreach (var (index, pet) in pets.Index())
        {
            if (!windows.TryGetValue(pet.Id, out var window))
            {
                var id = pet.Id;
                var scale = settings.Pet(id).ResolvedScale(settings.Scale);
                windows[id] = window = new(pet, InitialOrigin(id, index, scale), settings.ManualAnimation, scale, playClick);
                window.FrameChanged += () => Remember(id);
                window.MenuRequested += () => MenuRequested?.Invoke(id);
                Apply(window);
            }
            visible.Add(pet.Id);
            window.ShowPet();
        }
        ApplyMode();
    }

    public void Hide()
    {
        foreach (var id in visible) Close(id);
        visible = [];
        UpdateWalkTimer();
    }

    private void Close(string id)
    {
        if (!windows.TryGetValue(id, out var window)) return;
        Remember(id);
        windows.Remove(id);
        walks.Remove(id);
        window.Close();
    }

    /// <summary>Starts walking, or the manual animation outside session mode.</summary>
    public void ApplyMode()
    {
        foreach (var id in visible)
        {
            var window = windows[id];
            if (Walks) window.SetState(Running(WalkFor(id, window).VelocityFrom(window.Frame.Origin)), randomStart: true);
            else if (settings.Mode == BehaviorMode.Manual) window.SetState(settings.ManualAnimation);
        }
        UpdateWalkTimer();
    }

    public void SetSessionState(string id, AnimationState state)
    {
        if (!Walks) windows.GetValueOrDefault(id)?.SetState(state);
    }

    public void SetTip(string id, string text) => windows.GetValueOrDefault(id)?.SetTip(text);

    public void MoveToScreen(string id, ScreenInfo screen)
    {
        if (!windows.TryGetValue(id, out var window)) return;
        var area = screen.WorkArea;
        // Crossing displays can change the pixel size, so place it once more with the final size.
        for (var pass = 0; pass < 2; pass++)
        {
            var frame = window.Frame;
            window.MoveTo((frame with { X = area.Center.X - frame.Width / 2, Y = area.Bottom - frame.Height - 80 * screen.Scale }).FittedTo(area).Origin);
        }
        Remember(id, screen);
    }

    public void Recover()
    {
        foreach (var (id, window) in windows)
        {
            var screen = ScreenFor(id, window.Frame);
            for (var pass = 0; pass < 2; pass++) window.MoveTo(window.Frame.FittedTo(screen.WorkArea).Origin);
            Remember(id, screen);
        }
    }

    /// <summary>Brings pets back from a disconnected display without forgetting which display they belong to.</summary>
    private void DisplaysChanged(object? sender, EventArgs e) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
    {
        var screens = ScreenInfo.All();
        foreach (var window in windows.Values.Where(window => !screens.Any(screen => screen.WorkArea.Contains(window.Frame.Center))))
            for (var pass = 0; pass < 2; pass++) window.MoveTo(window.Frame.FittedTo(ScreenInfo.Containing(window.Frame).WorkArea).Origin);
    });

    private void Remember(string id, ScreenInfo? screen = null)
    {
        var frame = windows[id].Frame;
        settings.Pets[id] = settings.Pet(id) with { Frame = frame, ScreenId = (screen ?? ScreenInfo.Containing(frame)).Id };
        settings.Save();
    }

    private ScreenInfo ScreenFor(string id, PetRect? frame)
    {
        var saved = settings.Pet(id).ScreenId;
        var screens = ScreenInfo.All();
        return screens.Find(screen => screen.Id == saved)
            ?? (frame is { } value ? screens.Find(screen => screen.WorkArea.Intersects(value)) : null) ?? screens[0];
    }

    private PetPoint InitialOrigin(string id, int index, double scale)
    {
        var saved = settings.Pet(id).Frame;
        var screen = ScreenFor(id, saved);
        var (area, dpi) = (screen.WorkArea, screen.Scale);
        var (width, height) = PetWindow.Size(scale);
        width *= dpi;
        height *= dpi;
        if (saved is { } frame) return (frame with { Width = width, Height = height }).FittedTo(area).Origin;
        return new(Math.Max(area.X + 24 * dpi, area.Right - width - 80 * dpi - index * (width + 22 * dpi)),
            Math.Max(area.Y + 24 * dpi, area.Bottom - height - (96 + index % 2 * 32) * dpi));
    }

    private void UpdateWalkTimer()
    {
        var walk = Walks && visible.Any(id => !windows[id].PositionLocked);
        if (walk == walkTimer.IsEnabled) return;
        lastTick = Now;
        walkTimer.IsEnabled = walk;
    }

    private Walk WalkFor(string id, PetWindow window) =>
        walks.TryGetValue(id, out var walk) ? walk : walks[id] = NewWalk(window.Frame, ScreenInfo.Containing(window.Frame));

    private static Walk NewWalk(PetRect frame, ScreenInfo screen)
    {
        var (area, dpi) = (screen.WorkArea, screen.Scale);
        double Pick(double start, double length, double size) =>
            start + 24 * dpi + Random.Shared.NextDouble() * Math.Max(0, length - size - 48 * dpi);
        return new(new(Pick(area.X, area.Width, frame.Width), Pick(area.Y, area.Height, frame.Height)),
            (38 + Random.Shared.NextDouble() * 24) * dpi, Now + 6 + Random.Shared.NextDouble() * 8);
    }

    private static AnimationState Running(PetPoint velocity) => velocity.X < 0 ? AnimationState.RunningLeft : AnimationState.RunningRight;

    private void MoveWalkingPets()
    {
        var now = Now;
        var elapsed = Math.Min(now - lastTick, 0.1);
        lastTick = now;
        foreach (var id in visible)
        {
            var window = windows[id];
            if (window.IsDragging || window.PositionLocked) continue;
            var frame = window.Frame;
            var screen = ScreenInfo.Containing(frame);
            var walk = WalkFor(id, window);
            if (now >= walk.RetargetAt || frame.Origin.DistanceTo(walk.Target) < 32 * screen.Scale) walk = NewWalk(frame, screen);
            var velocity = walk.VelocityFrom(frame.Origin);
            var next = frame with { X = frame.X + velocity.X * elapsed, Y = frame.Y + velocity.Y * elapsed };
            var fitted = next.FittedTo(screen.WorkArea);
            if (fitted != next)
            {
                walk = NewWalk(fitted, screen);
                velocity = walk.VelocityFrom(fitted.Origin);
            }
            walks[id] = walk;
            window.MoveTo(fitted.Origin);
            window.SetState(Running(velocity));
        }
    }

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= DisplaysChanged;
        Hide();
    }
}
