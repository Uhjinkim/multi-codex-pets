using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using MultiCodexPets.Core;
using static MultiCodexPets.Loc;

namespace MultiCodexPets;

/// <summary>Base for the settings windows: control builders that stay in sync with <see cref="AppController"/>.</summary>
internal abstract class AppWindow : Window
{
    protected const string Primary = "TextFillColorPrimaryBrush", Secondary = "TextFillColorSecondaryBrush",
        Accent = "AccentFillColorDefaultBrush", Card = "CardBackgroundFillColorDefaultBrush", CardLine = "CardStrokeColorDefaultBrush";
    private static readonly FontFamily Symbols = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    private readonly List<Action> bindings = [];
    private bool refreshing;
    protected AppController App { get; }
    protected ScaleTransform Zoom { get; } = new(1, 1);

    protected AppWindow(AppController app)
    {
        App = app;
        ThemeMode = ThemeMode.System;
        FontSize = 14;
        UseLayoutRounding = true;
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/app.ico"));
        app.Changed += Refresh;
    }

    protected override void OnClosed(EventArgs e)
    {
        App.Changed -= Refresh;
        base.OnClosed(e);
    }

    /// <summary>Sizes a pet window to its content, within its owner's display.</summary>
    protected void SizeAsSheet(double width, double height)
    {
        var area = SystemParameters.WorkArea;
        Width = Math.Min(width, area.Width - 40);
        Height = Math.Min(height, area.Height - 40);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        PreviewKeyDown += (_, key) => { if (key.Key == Key.Escape && !key.Handled) Close(); };
    }

    // Binding

    /// <summary>Runs now and after every app change.</summary>
    protected void Bind(Action update)
    {
        bindings.Add(update);
        Quietly(update);
    }

    protected void Refresh()
    {
        foreach (var update in bindings.ToArray()) Quietly(update);
    }

    /// <summary>Lets an update set control values without the controls reporting them as user input.</summary>
    private void Quietly(Action update)
    {
        var nested = refreshing;
        refreshing = true;
        try { update(); }
        finally { refreshing = nested; }
    }

    private void FromUser(Action action)
    {
        if (!refreshing) action();
    }

    /// <summary>Rebuilds a list only when its key changes, keeping keyboard focus on the same row.</summary>
    protected void BindList(Panel panel, Func<string> key, Func<IEnumerable<UIElement>> build)
    {
        string? current = null;
        Bind(() =>
        {
            var next = key();
            if (next == current) return;
            current = next;
            var focused = panel.IsKeyboardFocusWithin ? (Keyboard.FocusedElement as FrameworkElement)?.Uid : null;
            panel.Children.Clear();
            foreach (var element in build()) panel.Children.Add(element);
            if (!string.IsNullOrEmpty(focused))
                Dispatcher.BeginInvoke(() => Descendants(panel).OfType<FrameworkElement>().FirstOrDefault(element => element.Uid == focused)?.Focus());
        });
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root) =>
        LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().SelectMany(child => Descendants(child).Prepend(child));

    // Text and layout

    protected static TextBlock Text(string text, double size = 14, string brush = Primary, bool bold = false)
    {
        var block = new TextBlock
        {
            Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        };
        block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return block;
    }

    protected static TextBlock Detail(string text) => Text(text, 12, Secondary);

    protected TextBlock Live(Func<string> text, double size = 14, string brush = Primary, bool bold = false)
    {
        var block = Text("", size, brush, bold);
        Bind(() => block.Text = text());
        return block;
    }

    protected static StackPanel Column(double gap, params UIElement[] children) => Stack(new StackPanel(), gap, children);

    protected static StackPanel Row(double gap, params UIElement[] children) =>
        Stack(new StackPanel { Orientation = Orientation.Horizontal }, gap, children);

    private static StackPanel Stack(StackPanel panel, double gap, UIElement[] children)
    {
        foreach (var child in children)
        {
            // Trailing gaps collapse together with hidden children.
            panel.Children.Add(new Border
            {
                Child = child,
                Padding = panel.Orientation == Orientation.Vertical ? new(0, 0, 0, gap) : new(0, 0, gap, 0),
            });
            BindingOperations.SetBinding(panel.Children[^1], VisibilityProperty, new Binding(nameof(Visibility)) { Source = child });
        }
        if (children.Length > 0) ((Border)panel.Children[^1]).Padding = default;
        return panel;
    }

    /// <summary>Puts <paramref name="right"/> at the trailing edge and gives the rest to <paramref name="left"/>.</summary>
    protected static DockPanel Between(UIElement left, UIElement right)
    {
        var panel = new DockPanel();
        var trailing = new Border { Child = right, Padding = new(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(trailing, Dock.Right);
        panel.Children.Add(trailing);
        panel.Children.Add(left);
        return panel;
    }

    protected static Border Section(string? title, params UIElement[] children)
    {
        var card = new Border { Child = Column(14, children), Padding = new(16), CornerRadius = new(8), BorderThickness = new(1) };
        card.SetResourceReference(Border.BackgroundProperty, Card);
        card.SetResourceReference(Border.BorderBrushProperty, CardLine);
        return title is null ? card : new Border { Child = Column(8, Text(title, 16, bold: true), card) };
    }

    protected static ScrollViewer Scroll(UIElement content) => new()
    {
        Content = new Border { Child = content, Padding = new(0, 0, 14, 0) }, Focusable = false,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
    };

    /// <summary>Scrolling content above a fixed bottom bar.</summary>
    protected UIElement Page(UIElement content, UIElement footer)
    {
        var bar = new Border { Child = footer, Padding = new(20, 14, 20, 14), BorderThickness = new(0, 1, 0, 0) };
        bar.SetResourceReference(Border.BorderBrushProperty, CardLine);
        DockPanel.SetDock(bar, Dock.Bottom);
        var page = new DockPanel { LayoutTransform = Zoom };
        page.Children.Add(bar);
        page.Children.Add(new Border { Child = content, Padding = new(20) });
        return page;
    }

    // Images

    protected static TextBlock Symbol(string glyph, double size = 16)
    {
        var icon = Text(glyph, size);
        icon.FontFamily = Symbols;
        return icon;
    }

    /// <summary>Monochrome marks follow the text color; colored marks keep their own.</summary>
    protected static FrameworkElement BrandIcon(AgentKind kind, double size)
    {
        var bitmap = new BitmapImage(new Uri($"pack://application:,,,/Icons/{kind.ToString().ToLowerInvariant()}.png"));
        FrameworkElement mark;
        if (kind is AgentKind.Codex or AgentKind.Orca)
        {
            var shape = new Rectangle { OpacityMask = new ImageBrush(bitmap) { Stretch = Stretch.Uniform } };
            shape.SetResourceReference(Shape.FillProperty, Primary);
            mark = shape;
        }
        else mark = new Image { Source = bitmap };
        RenderOptions.SetBitmapScalingMode(mark, BitmapScalingMode.HighQuality);
        mark.Width = mark.Height = size;
        return mark;
    }

    protected FrameworkElement PetImage(PetPackage pet, double width)
    {
        var image = new Image { Width = width, Height = width * PetAtlas.CellHeight / PetAtlas.CellWidth, Source = App.Preview(pet) };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }

    // Controls

    protected static Button Press(object content, Action action, string? name = null)
    {
        var button = new Button { Content = content, VerticalAlignment = VerticalAlignment.Center };
        if (name is not null)
        {
            button.ToolTip = name;
            AutomationProperties.SetName(button, name);
        }
        button.Click += (_, _) => action();
        return button;
    }

    protected Button Done()
    {
        var button = Press(T("Done"), Close);
        button.IsDefault = true;
        button.MinWidth = 88;
        button.SetResourceReference(StyleProperty, "AccentButtonStyle");
        return button;
    }

    protected CheckBox Check(string text, Func<bool> get, Action<bool> set)
    {
        var box = new CheckBox { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap } };
        AutomationProperties.SetName(box, text);
        Bind(() => box.IsChecked = get());
        box.Click += (_, _) => set(box.IsChecked == true);
        return box;
    }

    protected ComboBox Choose<TValue>(string name, IEnumerable<TValue> values, Func<TValue, string> label, Func<TValue> get, Action<TValue> set)
    {
        var options = values.ToArray();
        var box = new ComboBox { MinWidth = 200, ItemsSource = options.Select(label).ToArray(), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, name);
        Bind(() => box.SelectedIndex = Array.IndexOf(options, get()));
        box.SelectionChanged += (_, _) => FromUser(() => { if (box.SelectedIndex >= 0) set(options[box.SelectedIndex]); });
        box.PreviewMouseWheel += (_, wheel) =>
        {
            if (box.IsDropDownOpen) return;
            // Scroll the page instead of silently changing the setting.
            wheel.Handled = true;
            (box.Parent as UIElement)?.RaiseEvent(new MouseWheelEventArgs(wheel.MouseDevice, wheel.Timestamp, wheel.Delta) { RoutedEvent = MouseWheelEvent });
        };
        return box;
    }

    /// <summary>A slider with its title and current value. The value is saved in <paramref name="step"/> increments.</summary>
    protected UIElement Slide(string name, double minimum, double maximum, double step, Func<double> get, Action<double> set, Func<double, string> format)
    {
        var slider = new Slider
        {
            Minimum = minimum, Maximum = maximum, TickFrequency = step, SmallChange = step, LargeChange = step * 5,
            IsSnapToTickEnabled = true, IsMoveToPointEnabled = true,
        };
        AutomationProperties.SetName(slider, name);
        Bind(() => slider.Value = get());
        slider.ValueChanged += (_, change) => FromUser(() => set(Math.Round(change.NewValue, 2)));
        return Column(4, Between(Text(name), Live(() => format(get()), brush: Secondary)), slider);
    }

    protected static string Percent(double value) => $"{Math.Round(value * 100)}%";

    /// <summary>Equal-width choices; exactly one is selected.</summary>
    protected UniformGrid Segments<TValue>(string name, IEnumerable<(TValue Value, object Content, string Label)> options, Func<TValue> get, Action<TValue> set)
    {
        var grid = new UniformGrid { Rows = 1 };
        AutomationProperties.SetName(grid, name);
        var group = Guid.NewGuid().ToString();
        foreach (var (value, content, label) in options)
        {
            var button = new RadioButton
            {
                Content = content, GroupName = group, Margin = new(2), HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center, MinHeight = 34,
            };
            button.SetResourceReference(StyleProperty, typeof(ToggleButton));
            FollowSelection(button);
            AutomationProperties.SetName(button, label);
            Bind(() => button.IsChecked = EqualityComparer<TValue>.Default.Equals(value, get()));
            button.Click += (_, _) => set(value);
            grid.Children.Add(button);
        }
        return grid;
    }

    /// <summary>Keeps explicit text readable on the accent color of a selected button.</summary>
    protected static void FollowSelection(ToggleButton button)
    {
        var texts = Descendants(button).OfType<TextBlock>().ToArray();
        void Update(object? sender, RoutedEventArgs? change)
        {
            foreach (var text in texts)
                text.SetResourceReference(TextBlock.ForegroundProperty, button.IsChecked == true ? "TextOnAccentFillColorPrimaryBrush" : Primary);
        }
        button.Checked += Update;
        button.Unchecked += Update;
        Update(null, null);
    }

    /// <summary>A search box with placeholder text. Enter submits it.</summary>
    protected static (TextBox Box, UIElement View) Search(string placeholder, Action<string>? changed = null, Action? submit = null)
    {
        var box = new TextBox { VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, placeholder);
        var hint = Text(placeholder, brush: Secondary);
        hint.IsHitTestVisible = false;
        hint.Margin = new(12, 0, 0, 0);
        hint.TextWrapping = TextWrapping.NoWrap;
        box.TextChanged += (_, _) =>
        {
            hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            changed?.Invoke(box.Text);
        };
        box.KeyDown += (_, key) =>
        {
            if (key.Key != Key.Enter || submit is null) return;
            key.Handled = true;
            submit();
        };
        var grid = new Grid();
        grid.Children.Add(box);
        grid.Children.Add(hint);
        return (box, grid);
    }

    protected static Visibility ShowIf(bool condition) => condition ? Visibility.Visible : Visibility.Collapsed;

    protected UIElement GlobalVolume()
    {
        var sliders = Column(12,
            Slide(T("Click Volume"), 0, 1, 0.01, () => App.Settings.ClickVolume, value => App.SetVolume(PetSoundRole.Click, value), Percent),
            Slide(T("Alert Volume"), 0, 1, 0.01, () => App.Settings.AlertVolume, value => App.SetVolume(PetSoundRole.Notification, value), Percent));
        Bind(() => sliders.IsEnabled = !App.Settings.SoundsMuted);
        return Column(12, Check(T("Mute All Pets"), () => App.Settings.SoundsMuted, App.SetMuted), sliders);
    }

    protected UIElement ReduceMotionLink()
    {
        var status = Detail("");
        void Show() => status.Text = T(Motion.IsReduced ? "Reduce Motion is on" : "Reduce Motion is off");
        void SystemChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs change) => Show();
        SystemParameters.StaticPropertyChanged += SystemChanged;
        Closed += (_, _) => SystemParameters.StaticPropertyChanged -= SystemChanged;
        Show();
        var link = new Hyperlink(new Run(T("Open Motion Accessibility Settings…")))
        {
            ToolTip = T("Opens Windows accessibility settings. Turning off Animation effects reduces motion in all apps."),
        };
        // Windows 11 has a dedicated page; Windows 10 keeps the switch under Display.
        link.Click += (_, _) => AppController.Open(Environment.OSVersion.Version.Build >= 22000
            ? "ms-settings:easeofaccess-visualeffects" : "ms-settings:easeofaccess-display");
        return Column(4, status, new TextBlock(link) { FontSize = 12 });
    }
}
