using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MultiCodexPets.Core;

namespace MultiCodexPets;

/// <summary>A floating pet and its name label. Positions are physical pixels.</summary>
internal sealed class PetWindow : Window
{
    private readonly nint handle;
    private readonly PetSprite sprite;
    private readonly Action<string> playClick;
    private OverlayLabel? label;
    private PetPoint origin;
    private string petName = "";
    private PetNameLabel style = new();

    public PetPackage Pet => sprite.Pet;
    public bool IsDragging => sprite.IsDragging;
    public bool PositionLocked { get => sprite.PositionLocked; set => sprite.PositionLocked = value; }
    public CursorTracking Tracking { set => sprite.Tracking = value; }
    public event Action? FrameChanged, MenuRequested;

    public PetWindow(PetPackage pet, PetPoint origin, AnimationState state, double scale, Action<string> playClick)
    {
        this.playClick = playClick;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Title = pet.DisplayName;
        (Width, Height) = Size(scale);
        Content = sprite = new PetSprite(pet, state, interactive: true) { WindowOrigin = () => this.origin };
        ToolTipService.SetInitialShowDelay(sprite, 600);
        sprite.Dragged += MoveTo;
        sprite.DragEnded += () => { PositionLabel(); FrameChanged?.Invoke(); };
        sprite.Clicked += () => this.playClick(Pet.Id);
        sprite.MouseRightButtonUp += (_, _) => MenuRequested?.Invoke();
        handle = Native.MakeOverlay(this, clickThrough: false);
        MoveTo(origin);
    }

    /// <summary>Device-independent size of a pet.</summary>
    public static (double Width, double Height) Size(double scale) =>
        (80 * scale, 80.0 * PetAtlas.CellHeight / PetAtlas.CellWidth * scale);

    private double Dpi => VisualTreeHelper.GetDpi(this).DpiScaleX;
    public PetRect Frame => new(origin.X, origin.Y, Width * Dpi, Height * Dpi);

    public void ShowPet()
    {
        if (IsVisible) return;
        Show();
        UpdateLabel();
    }

    public void SetState(AnimationState state, bool randomStart = false) => sprite.SetState(state, randomStart);

    public void SetTip(string text)
    {
        if (!Equals(sprite.ToolTip, text)) sprite.ToolTip = text;
    }

    public void SetScale(double scale)
    {
        var (width, height) = Size(scale);
        if (Width == width && Height == height) return;
        (Width, Height) = (width, height);
        MoveTo(Frame.FittedTo(ScreenInfo.Containing(Frame).WorkArea).Origin);
        UpdateLabel();
    }

    public void SetLabel(string name, PetNameLabel next)
    {
        if (petName == name && style == next) return;
        (petName, style) = (name, next);
        UpdateLabel();
    }

    public void MoveTo(PetPoint target)
    {
        var dpi = Dpi;
        var delta = new PetPoint(target.X - origin.X, target.Y - origin.Y);
        origin = target;
        Native.Move(handle, target);
        if (Dpi != dpi)
        {
            // Windows picks its own position when the move crosses onto a display with another scale.
            origin = target;
            Native.Move(handle, target);
        }
        // Follow rigidly while dragging and refit to the screen edges after the drop.
        if (IsDragging) label?.Offset(delta);
        else PositionLabel();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        origin = Native.WindowOrigin(handle);
        UpdateLabel();
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        label?.Close();
        sprite.Dispose();
    }

    private void UpdateLabel()
    {
        if (!IsVisible || style.Position == LabelPosition.Hidden)
        {
            label?.Hide();
            return;
        }
        label ??= new OverlayLabel { Owner = this };
        label.Update(petName, style);
        PositionLabel();
        label.Show();
    }

    private void PositionLabel()
    {
        if (label is null || style.Position == LabelPosition.Hidden) return;
        var dpi = Dpi;
        label.MoveTo(style.Frame(Frame, label.Width * dpi, label.Height * dpi, ScreenInfo.Containing(Frame).WorkArea, 3 * dpi).Origin);
    }

    private sealed class OverlayLabel : Window
    {
        private readonly nint handle;
        private PetPoint origin;

        public OverlayLabel()
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            handle = Native.MakeOverlay(this, clickThrough: true);
        }

        public void Update(string name, PetNameLabel style)
        {
            var content = NameLabelView.Create(name, style);
            content.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            (Width, Height) = (Math.Ceiling(content.DesiredSize.Width), Math.Ceiling(content.DesiredSize.Height));
            Content = content;
        }

        public void MoveTo(PetPoint target)
        {
            origin = target;
            Native.Move(handle, target);
        }

        public void Offset(PetPoint delta) => MoveTo(new(origin.X + delta.X, origin.Y + delta.Y));
    }
}

/// <summary>The label drawing shared by desktop pets and the settings preview.</summary>
internal static class NameLabelView
{
    public static Border Create(string name, PetNameLabel style) => new()
    {
        MinWidth = 36, MaxWidth = 280, Padding = new Thickness(8, 4, 8, 4), CornerRadius = new CornerRadius(6),
        HorizontalAlignment = HorizontalAlignment.Center,
        Background = Brush(PetNameLabel.Rgb(style.BackgroundHex, 0), Math.Clamp(style.BackgroundOpacity, 0, 1)),
        Child = new TextBlock
        {
            Text = name, FontSize = Math.Clamp(style.FontSize, 9, 28), FontWeight = FontWeights.Medium,
            Foreground = Brush(PetNameLabel.Rgb(style.ColorHex, 0xFFFFFF)),
            TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
        },
    };

    public static SolidColorBrush Brush(uint rgb, double opacity = 1) =>
        new(Color.FromArgb((byte)Math.Round(opacity * 255), (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
}
