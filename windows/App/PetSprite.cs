using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MultiCodexPets.Core;
using SkiaSharp;

namespace MultiCodexPets;

internal static class Motion
{
    /// <summary>Follows Windows Settings, Accessibility, Visual effects, Animation effects.</summary>
    public static bool IsReduced => !SystemParameters.ClientAreaAnimation;
}

/// <summary>Draws and animates one pet. Dispose it to stop its timers.</summary>
internal sealed class PetSprite : Border, IDisposable
{
    private readonly SKBitmap? sheet;
    private readonly Dictionary<AnimationFrame, BitmapSource> cells = [];
    private readonly Image image = new() { Stretch = Stretch.Fill };
    private readonly DispatcherTimer frameTimer = new(DispatcherPriority.Render);
    private readonly DispatcherTimer pointerTimer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromSeconds(1 / 30.0) };
    private readonly CursorShakeTracker shake = new();
    private readonly bool interactive;
    private AnimationFrame[] frames = [];
    private int frameIndex;
    private AnimationFrame? lookFrame;
    private AnimationState state;
    private AnimationState? transient;
    private PetPoint dragCursor, dragOrigin;
    private DragDirectionTracker? dragDirection;
    private bool moved, disposed;

    public PetPackage Pet { get; }
    public bool IsDragging { get; private set; }
    public bool PositionLocked { get; set; }
    public Func<PetPoint>? WindowOrigin { get; init; }
    public event Action<PetPoint>? Dragged;
    public event Action? DragEnded, Clicked;

    public CursorTracking Tracking
    {
        get;
        set { if (field != value) { field = value; shake.Reset(); UpdatePointerTracking(); } }
    } = CursorTracking.Off;

    public PetSprite(PetPackage pet, AnimationState state, bool interactive)
    {
        Pet = pet;
        this.state = state;
        this.interactive = interactive;
        sheet = PetImages.Sheet(pet);
        // Almost transparent, so the whole cell reacts to the mouse even as the drawing moves.
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        Child = image;
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        AutomationProperties.SetName(this, pet.DisplayName);
        frameTimer.Tick += (_, _) => { frameIndex = (frameIndex + 1) % frames.Length; ShowFrame(); };
        pointerTimer.Tick += (_, _) => UpdateLook();
        SystemParameters.StaticPropertyChanged += SystemParameterChanged;
        IsVisibleChanged += (_, _) => UpdatePointerTracking();
        Restart(state);
    }

    public void Dispose()
    {
        // Closing still raises visibility and mouse events; they must not touch the freed sheet.
        disposed = true;
        SystemParameters.StaticPropertyChanged -= SystemParameterChanged;
        frameTimer.Stop();
        pointerTimer.Stop();
        sheet?.Dispose();
    }

    public static BitmapSource Bitmap(byte[] pixels)
    {
        var bitmap = BitmapSource.Create(PetAtlas.CellWidth, PetAtlas.CellHeight, 96, 96, PixelFormats.Pbgra32, null, pixels, PetAtlas.CellWidth * 4);
        bitmap.Freeze();
        return bitmap;
    }

    public void SetState(AnimationState next, bool randomStart = false)
    {
        if (state == next && !randomStart) return;
        state = next;
        if (transient is null) Restart(next, randomStart);
    }

    private double Dpi => VisualTreeHelper.GetDpi(this).DpiScaleX;

    private void SystemParameterChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs change)
    {
        if (change.PropertyName != nameof(SystemParameters.ClientAreaAnimation)) return;
        Restart(transient ?? state);
        UpdatePointerTracking();
    }

    private void UpdatePointerTracking()
    {
        if (disposed) return;
        pointerTimer.IsEnabled = Tracking != CursorTracking.Off && Pet.Version == 2 && IsVisible && !Motion.IsReduced;
        UpdateLook();
    }

    private void UpdateLook()
    {
        AnimationFrame? next = null;
        if (pointerTimer.IsEnabled && state.AllowsCursorTracking() && transient is null && !IsDragging
            && PresentationSource.FromVisual(this) is not null)
        {
            var pointer = Native.Cursor();
            var dpi = Dpi;
            if (Tracking == CursorTracking.Always
                || shake.Update(new(pointer.X / dpi, pointer.Y / dpi), Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency))
            {
                var center = PointToScreen(new Point(ActualWidth / 2, ActualHeight / 2));
                next = PetAtlas.LookFrame(pointer, new(center.X, center.Y), Math.Min(ActualWidth, ActualHeight) * 0.25 * dpi);
            }
        }
        else shake.Reset();
        if (lookFrame == next) return;
        lookFrame = next;
        Draw();
    }

    private void SetTransient(AnimationState? next)
    {
        if (transient == next) return;
        var reverses = (transient, next) is (AnimationState.RunningLeft, AnimationState.RunningRight)
            or (AnimationState.RunningRight, AnimationState.RunningLeft);
        transient = next;
        if (reverses)
        {
            // Both running rows share timing; keep the current frame and its scheduled tick.
            frames = AnimationTimeline.Frames(next!.Value, Motion.IsReduced);
            Draw();
        }
        else Restart(next ?? state);
    }

    private void Restart(AnimationState animation, bool randomStart = false)
    {
        frames = AnimationTimeline.Frames(animation, Motion.IsReduced);
        frameIndex = randomStart ? Random.Shared.Next(frames.Length) : 0;
        UpdateLook();
        ShowFrame();
    }

    private void ShowFrame()
    {
        if (disposed) return;
        frameTimer.Stop();
        frameTimer.Interval = TimeSpan.FromMilliseconds(frames[frameIndex].DurationMs);
        if (frames.Length > 1) frameTimer.Start();
        Draw();
    }

    private void Draw()
    {
        if (sheet is null || disposed) return;
        var frame = lookFrame ?? frames[frameIndex];
        var key = frame with { DurationMs = 0 };
        if (!cells.TryGetValue(key, out var cell))
        {
            var (source, mirrored) = Pet.DirectionLayout?.Resolve(key) ?? (key, false);
            cells[key] = cell = Bitmap(PetImages.Cell(sheet, source, mirrored));
        }
        image.Source = cell;
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        if (interactive && Pet.Version == 1 && transient is null) SetTransient(AnimationState.Jumping);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (transient == AnimationState.Jumping) SetTransient(null);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!interactive || !CaptureMouse()) return;
        IsDragging = true;
        moved = false;
        dragCursor = Native.Cursor();
        dragOrigin = WindowOrigin?.Invoke() ?? default;
        dragDirection = new(dragCursor.X / Dpi);
        UpdateLook();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!IsDragging) return;
        var cursor = Native.Cursor();
        if (!double.IsFinite(cursor.X)) return;
        if (cursor.DistanceTo(dragCursor) > 4 * Dpi) moved = true;
        if (!moved || PositionLocked) return;
        Dragged?.Invoke(new(dragOrigin.X + cursor.X - dragCursor.X, dragOrigin.Y + cursor.Y - dragCursor.Y));
        if (dragDirection?.Update(cursor.X / Dpi) is { } direction) SetTransient(direction);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var clicked = IsDragging && !moved && new Rect(RenderSize).Contains(e.GetPosition(this));
        ReleaseMouseCapture();
        if (clicked) Clicked?.Invoke();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (!IsDragging) return;
        IsDragging = false;
        if (moved) DragEnded?.Invoke();
        SetTransient(null);
        UpdateLook();
    }
}
