using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using MultiCodexPets.Core;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;
using static MultiCodexPets.Loc;

namespace MultiCodexPets;

internal sealed class PetDetailsWindow : AppWindow
{
    private readonly PetPackage pet;
    private PetPreferences Preference => App.Settings.Pet(pet.Id);
    private PetNameLabel LabelStyle => Preference.NameLabel;

    public PetDetailsWindow(AppController app, PetPackage pet) : base(app)
    {
        this.pet = pet;
        Title = T("Pet Settings");
        SizeAsSheet(560, 760);
        Content = Page(Scroll(Controls()), Between(Detail(T("Changes apply immediately.")), Done()));
    }

    private void Set(Func<PetPreferences, PetPreferences> change) => App.SetPet(pet.Id, change);
    private void SetLabel(Func<PetNameLabel, PetNameLabel> change) => Set(value => value with { NameLabel = change(value.NameLabel) });

    private UIElement Controls()
    {
        Button save = null!;
        var name = new TextBox { Text = App.DisplayName(pet), VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(name, T("Pet Name"));
        void Save()
        {
            if (PetPreferences.CleanName(name.Text) is not { } value) return;
            Set(preference => preference with { CustomName = value });
            name.Text = App.DisplayName(pet);
        }
        save = Press(T("Save"), Save);
        void UpdateSave() => save.IsEnabled = PetPreferences.CleanName(name.Text) is { } value && value != App.DisplayName(pet);
        name.TextChanged += (_, _) => UpdateSave();
        name.KeyDown += (_, key) => { if (key.Key == System.Windows.Input.Key.Enter) { key.Handled = true; Save(); } };
        Bind(UpdateSave);
        var original = Press(T("Use Original Name"), () =>
        {
            Set(preference => preference with { CustomName = null });
            name.Text = App.DisplayName(pet);
        });
        Bind(() => original.Visibility = ShowIf(Preference.CustomName is not null));

        List<UIElement> general =
        [
            Between(name, Row(8, save, original)),
            Between(Text(T("Pet Size")), Choose<double?>(T("Pet Size"), AppController.SizePercents.Select(percent => (double?)(percent / 100.0)).Prepend(null),
                value => value is { } scale ? Percent(scale) : T("Use Shared Size"), () => Preference.Scale, value => Set(preference => preference with { Scale = value }))),
        ];
        if (pet.Version == 2)
            general.Add(Between(Text(T("Cursor Tracking")), Choose(T("Cursor Tracking"), Enum.GetValues<CursorTracking>(), mode => T(mode.Key()),
                () => App.TrackingFor(pet.Id), mode => Set(preference => preference with { CursorTracking = mode }))));
        general.Add(Check(T("Lock Position"), () => Preference.PositionLocked, value => Set(preference => preference with { PositionLocked = value })));
        general.Add(Check(T("Mute This Pet"), () => Preference.Muted, value => Set(preference => preference with { Muted = value })));
        var shown = App.SelectedPets.Any(item => item.Id == pet.Id);
        var screens = ScreenInfo.All();
        if (screens.Count > 1)
        {
            var move = new WrapPanel { IsEnabled = shown };
            foreach (var screen in screens)
            {
                var button = Press(screen.Name, () => App.MovePet(pet.Id, screen));
                button.Margin = new(0, 0, 8, 8);
                move.Children.Add(button);
            }
            general.Add(Column(6, Text(T("Move to Display")), move));
        }
        var change = Press(T("Change Session…"), () => App.RequestSessionChange(pet.Id));
        change.IsEnabled = shown;
        var open = Press(T("Open Agent App"), () => App.OpenAgentApp(pet.Id));
        Bind(() => open.Visibility = ShowIf(App.AssignedSession(pet.Id) is not null));
        general.Add(Row(8, change, open));

        var title = Live(() => F("Settings for %@", App.DisplayName(pet)), 18, bold: true);
        return Column(16, title, Section(null, [.. general]), Section(T("Name Label"),
            LabelPreview(),
            Segments(T("Label Position"), Enum.GetValues<LabelPosition>().Select(position => (position, (object)T(position.Key()), T(position.Key()))),
                () => LabelStyle.Position, position => SetLabel(label => label with { Position = position })),
            Slide(T("Font Size"), 9, 28, 1, () => LabelStyle.FontSize, value => SetLabel(label => label with { FontSize = value }), value => F("%d pt", (int)value)),
            ColorRow(T("Text Color"), () => PetNameLabel.Rgb(LabelStyle.ColorHex, 0xFFFFFF), hex => SetLabel(label => label with { ColorHex = hex })),
            ColorRow(T("Background Color"), () => PetNameLabel.Rgb(LabelStyle.BackgroundHex, 0), hex => SetLabel(label => label with { BackgroundHex = hex })),
            Slide(T("Background Transparency"), 0, 1, 0.01, () => 1 - LabelStyle.BackgroundOpacity,
                value => SetLabel(label => label with { BackgroundOpacity = Math.Round(1 - value, 2) }), Percent),
            Detail(T("0% is opaque; 100% is fully transparent."))));
    }

    private UIElement LabelPreview()
    {
        var panel = new StackPanel { MinHeight = 120, HorizontalAlignment = HorizontalAlignment.Center };
        BindList(panel, () => $"{LabelStyle}{App.DisplayName(pet)}{Preference.ResolvedScale(App.Settings.Scale)}", () =>
        {
            var image = PetImage(pet, 80 * Preference.ResolvedScale(App.Settings.Scale));
            image.Margin = new(0, 3, 0, 3);
            var label = NameLabelView.Create(App.DisplayName(pet), LabelStyle);
            return LabelStyle.Position switch
            {
                LabelPosition.Above => [label, image],
                LabelPosition.Below => [image, label],
                _ => [image],
            };
        });
        return panel;
    }

    private UIElement ColorRow(string name, Func<uint> get, Action<string> set)
    {
        var swatch = new Border { Width = 40, Height = 18, CornerRadius = new(3), BorderThickness = new(1), BorderBrush = Brushes.Gray };
        Bind(() => swatch.Background = NameLabelView.Brush(get()));
        return Between(Text(name), Press(swatch, () =>
        {
            using var dialog = new WinForms.ColorDialog { FullOpen = true, Color = Drawing.Color.FromArgb(unchecked((int)(0xFF000000 | get()))) };
            var owner = new WinForms.NativeWindow();
            owner.AssignHandle(new System.Windows.Interop.WindowInteropHelper(this).Handle);
            try
            {
                if (dialog.ShowDialog(owner) == WinForms.DialogResult.OK) set($"{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}");
            }
            finally { owner.ReleaseHandle(); }
        }, name));
    }
}

internal sealed class PetAnimationWindow : AppWindow
{
    private readonly PetPackage pet;
    private readonly Border stage = new() { Width = 144, Height = 156, HorizontalAlignment = HorizontalAlignment.Center };
    private PetSprite? sprite;
    private AnimationState animation = AnimationState.Idle;
    private bool previewsGaze;

    public PetAnimationWindow(AppController app, PetPackage pet) : base(app)
    {
        this.pet = pet;
        Title = T("Preview animations");
        SizeAsSheet(600, 740);
        AutomationProperties.SetName(stage, T("Preview animations"));
        List<UIElement> items =
        [
            Between(Text(F("Animations for %@", app.DisplayName(pet)), 18, bold: true), Text(pet.Version == 2 ? "V2" : "", brush: Secondary)),
            Detail(T("Select an animation to preview. Your desktop pet stays unchanged.")),
        ];
        if (pet.Version == 2) items.Add(Check(T("Preview Cursor Tracking"), () => previewsGaze, value => Preview(animation, value)));
        items.Add(ReduceMotionLink());
        items.Add(stage);
        if (pet.Version == 2)
        {
            var hint = Detail(T("Move the cursor around the preview to see all 16 look directions. Reduce Motion takes priority."));
            Bind(() => hint.Visibility = ShowIf(previewsGaze));
            items.Add(hint);
        }
        if (pet.IsCustom)
            items.Add(Row(0, Press(T("Arrange Direction Frames…"), () => new PetDirectionWindow(app, Current) { Owner = this }.ShowDialogFor(this))));
        var choices = Segments(T("Animation"), Enum.GetValues<AnimationState>().Select(state => (state, (object)T(state.DisplayName()), T(state.DisplayName()))),
            () => previewsGaze ? (AnimationState)(-1) : animation, state => Preview(state, false));
        choices.Rows = 0;
        choices.Columns = 3;
        items.Add(choices);
        Content = Page(Scroll(Column(16, [.. items])), Between(Detail(T("Set session animations in Behavior.")), Done()));
        Bind(() =>
        {
            // A refresh or a saved frame layout replaces the package.
            if (ReferenceEquals(sprite?.Pet, Current)) return;
            sprite?.Dispose();
            stage.Child = sprite = new PetSprite(Current, animation, interactive: false);
            Apply();
        });
        Closed += (_, _) => sprite?.Dispose();
    }

    private PetPackage Current => App.Pets.Find(item => item.Id == pet.Id) ?? pet;

    private void Preview(AnimationState state, bool gaze)
    {
        (animation, previewsGaze) = (state, gaze);
        Apply();
        Refresh();
    }

    private void Apply()
    {
        sprite!.Tracking = previewsGaze ? CursorTracking.Always : CursorTracking.Off;
        sprite.SetState(previewsGaze ? AnimationState.Idle : animation);
    }
}

internal sealed class PetDirectionWindow : AppWindow
{
    private readonly PetPackage pet;
    private readonly string? hash;
    private readonly PetDirectionLayout original;
    private readonly ImageSource[] thumbnails = [];
    private PetDirectionLayout draft;
    private int? selected;

    public PetDirectionWindow(AppController app, PetPackage pet) : base(app)
    {
        this.pet = pet;
        Title = F("Arrange frames for %@", app.DisplayName(pet));
        SizeAsSheet(700, pet.Version == 2 ? 720 : 480);
        var before = pet.SheetHash();
        using (var sheet = PetImages.Sheet(pet))
            if (sheet is not null)
                thumbnails = [.. Enumerable.Range(0, pet.Version == 2 ? 32 : 16).Select(index => PetSprite.Bitmap(PetImages.Cell(sheet, PetDirectionLayout.Frame(index))))];
        // Editing frames that changed on disk while loading would save the wrong layout.
        if (thumbnails.Length > 0 && before == pet.SheetHash()) hash = before;
        original = app.Settings.Pet(pet.Id).DirectionLayout is { } saved && saved.SheetHash == hash
            ? PetDirectionLayout.From(saved.Cells) ?? new() : new();
        draft = original.Copy();
        Content = Page(Scroll(hash is null
            ? Text(T("Could not read the sprite frames. Refresh pets and try again."), brush: Secondary) : Editor()), Footer());
    }

    /// <summary>Blocks only <paramref name="parent"/>, so desktop pets keep responding.</summary>
    public void ShowDialogFor(Window parent)
    {
        parent.IsEnabled = false;
        Closing += (_, _) => { parent.IsEnabled = true; parent.Activate(); };
        Show();
    }

    private UIElement Editor()
    {
        var flip = Press(T("Flip Selected Frame"), () => { draft.Mirror(selected!.Value); Refresh(); });
        Bind(() => flip.IsEnabled = selected is not null);
        List<UIElement> items =
        [
            Detail(T("Select two frames to swap them. Select a frame to flip it horizontally.")),
            Row(8, Press(T("Swap Running Rows"), () => { draft.SwapRunningRows(); selected = null; Refresh(); }), flip),
            FrameRow("Run Right", 0), FrameRow("Run Left", 8),
        ];
        if (pet.Version == 2)
            items.AddRange([Text(T("Cursor Tracking"), 16, bold: true), FrameRow("Up to Lower Right", 16), FrameRow("Down to Upper Left", 24)]);
        return Column(14, [.. items]);
    }

    private UIElement FrameRow(string title, int start)
    {
        var grid = new UniformGrid { Rows = 1, Margin = new(-2, 0, -2, 0) };
        for (var offset = 0; offset < 8; offset++)
        {
            var index = start + offset;
            var position = index < 16 ? $"{offset + 1}" : $"{(index - 16) * 22.5}°";
            var image = new Image { Height = 52, RenderTransformOrigin = new(0.5, 0.5) };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            var number = Detail(position);
            number.HorizontalAlignment = HorizontalAlignment.Center;
            var button = new ToggleButton { Content = Column(3, image, number), Margin = new(2), Padding = new(2, 4, 2, 4), HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(button, $"{T(title)}, {position}");
            FollowSelection(button);
            button.Click += (_, _) => Select(index);
            Bind(() =>
            {
                var cell = draft.Cells[index];
                image.Source = thumbnails[cell.Source];
                image.RenderTransform = new ScaleTransform(cell.Mirrored ? -1 : 1, 1);
                button.IsChecked = selected == index;
            });
            grid.Children.Add(button);
        }
        return Column(6, Text(T(title), bold: true), grid);
    }

    private void Select(int index)
    {
        if (selected is { } first && first != index && first < 16 == index < 16)
        {
            draft.Swap(first, index);
            selected = null;
        }
        else selected = selected == index ? null : index;
        Refresh();
    }

    private UIElement Footer()
    {
        var restore = Press(T("Restore Original Layout"), () => { draft = new(); selected = null; Refresh(); });
        Bind(() => restore.IsEnabled = hash is not null && !draft.Equals(new PetDirectionLayout()));
        var cancel = Press(T("Cancel"), Close);
        cancel.IsCancel = true;
        var apply = Press(T("Apply"), () =>
        {
            if (App.SaveDirectionLayout(pet, draft, hash!)) Close();
            else AppController.ShowError(this, T("Could not apply frame layout") + "\n" + T("The sprite file changed. Close this window, refresh pets, and try again."));
        });
        apply.IsDefault = true;
        apply.SetResourceReference(StyleProperty, "AccentButtonStyle");
        Bind(() => apply.IsEnabled = hash is not null && !draft.Equals(original));
        return Between(Row(0, restore), Row(8, cancel, apply));
    }
}

internal sealed class PetSoundWindow : AppWindow
{
    private readonly PetPackage pet;
    /// <summary>The edited alert pool; empty is the default pool.</summary>
    private string pool = "";
    private PetSoundRole previewRole = PetSoundRole.Click;
    private string? PoolKey => pool.Length == 0 ? null : pool;

    public PetSoundWindow(AppController app, PetPackage pet) : base(app)
    {
        this.pet = pet;
        Title = T("Sound settings");
        SizeAsSheet(760, 780);
        var playing = Live(() => app.PreviewingSound is { } sound ? Path.GetFileName(sound) : T("Use the play button to preview a file."), 12, Secondary);
        playing.TextWrapping = TextWrapping.NoWrap;
        playing.TextTrimming = TextTrimming.CharacterEllipsis;
        Content = Page(Scroll(Controls()), Between(playing, Row(8, Press(T("Open Sound Folder…"), () => app.OpenSoundFolder(this, pet.Id)), Done())));
        // Shows files added in Explorer when the user comes back.
        Activated += (_, _) => Refresh();
        Closed += (_, _) => app.StopPreview();
    }

    private static string PoolName(string key) => T(key switch { "" => "Default alerts", OrcaMessageEvent.SoundKey => "Orca message sent", _ => key });

    private UIElement Controls()
    {
        var volume = Slide(T("Pet Volume"), 0, 1, 0.01, () => App.Settings.Pet(pet.Id).SoundVolume,
            value => App.SetPet(pet.Id, preference => preference with { SoundVolume = value }), Percent);
        Bind(() => volume.IsEnabled = !App.Settings.Pet(pet.Id).Muted);
        var muted = Detail(T("All pet sounds are muted. Unmute in Global Volume to hear this pet."));
        Bind(() => muted.Visibility = ShowIf(App.Settings.SoundsMuted));

        TextBox search = null!;
        void Find()
        {
            App.StopPreview();
            AppController.Open(CatalogSearch.SoundUrl(search.Text));
        }
        (search, var searchView) = Search(T("Character name or alias"), submit: Find);
        search.Text = pet.DisplayName;

        var pools = Enum.GetValues<AgentActivity>().Where(activity => activity != AgentActivity.Unknown).Select(activity => activity.Raw())
            .Prepend("").Append(OrcaMessageEvent.SoundKey);
        var reset = Press(Symbol("\uE7A7"), () => App.ChangeSounds(this, sounds => sounds.UseDefaultPool(pet.Id, pool)), T("Use default pool"));
        Bind(() => reset.Visibility = ShowIf(pool.Length > 0));
        var preview = Segments(T("Preview volume"), new[] { (PetSoundRole.Click, "Click Volume"), (PetSoundRole.Notification, "Alert Volume") }
            .Select(item => (item.Item1, (object)T(item.Item2), T(item.Item2))), () => previewRole, role => { previewRole = role; App.StopPreview(); Refresh(); });
        var options = new WrapPanel();
        foreach (var element in new UIElement[]
        {
            Row(8, Text(T("Alert pool"), 12, Secondary), Choose(T("Alert pool"), pools, PoolName, () => pool, value => { pool = value; Refresh(); }), reset),
            Row(8, Text(T("Preview volume"), 12, Secondary), preview),
        }) options.Children.Add(new Border { Child = element, Padding = new(0, 0, 20, 6) });

        var files = new StackPanel();
        BindList(files, FilesKey, FileRows);
        var add = new WrapPanel();
        foreach (var (role, glyph, label) in new[] { (PetSoundRole.Click, "\uE710", "Add Click Sounds…"), (PetSoundRole.Notification, "\uEA8F", "Add Notification Sounds…") })
        {
            var button = Press(Row(8, Symbol(glyph, 14), Text(T(label))), () => App.ImportSounds(this, pet.Id, role, role == PetSoundRole.Click ? null : PoolKey));
            AutomationProperties.SetName(button, T(label));
            button.Margin = new(0, 0, 8, 0);
            add.Children.Add(button);
        }

        return Column(16,
            Row(14, PetImage(pet, 38), Column(4, Text(F("Sounds for %@", App.DisplayName(pet)), 18, bold: true), Detail(T("Choose multiple sounds for random playback.")))),
            Section(null,
                Check(T("Mute This Pet"), () => App.Settings.Pet(pet.Id).Muted, value => App.SetPet(pet.Id, preference => preference with { Muted = value })),
                volume, new Expander { Header = T("Global Volume — All Pets"), Content = new Border { Child = GlobalVolume(), Padding = new(12) } }, muted),
            Section(null, Between(searchView, Press(T("Find on Myinstants…"), Find)),
                Detail(T("Preview and download in your browser, then add the file as a click or alert sound below."))),
            Section(null, Live(() => F("Audio Files (%d)", App.Sounds(pet.Id).Count), 16, bold: true), add, options,
                Live(() => pool.Length == 0 ? T("The default alert pool is used unless a state has its own sounds.")
                    : F("Editing alert sounds for %@.", PoolName(pool)), 12, Secondary),
                files));
    }

    private string FilesKey() => string.Join('\n', App.Sounds(pet.Id).Append("|").Concat(App.Sounds(pet.Id, PetSoundRole.Click)).Append("|")
        .Concat(App.Sounds(pet.Id, PetSoundRole.Notification, PoolKey)).Append($"{App.PreviewingSound}|{App.Settings.SoundsMuted}|{App.Settings.Pet(pet.Id).Muted}"));

    private static Grid Columns(UIElement play, UIElement name, UIElement click, UIElement alert)
    {
        var grid = new Grid { Margin = new(0, 3, 0, 3) };
        foreach (var width in new[] { new GridLength(48), new GridLength(1, GridUnitType.Star), new GridLength(72), new GridLength(72) })
            grid.ColumnDefinitions.Add(new() { Width = width });
        foreach (var (column, element) in new[] { play, name, click, alert }.Index())
        {
            Grid.SetColumn(element, column);
            grid.Children.Add(element);
        }
        return grid;
    }

    private IEnumerable<UIElement> FileRows()
    {
        var files = App.Sounds(pet.Id);
        if (files.Count == 0)
        {
            yield return Text(T("Add audio files to enable sounds for this pet."), brush: Secondary);
            yield break;
        }
        yield return Columns(new Border(), Detail(T("Audio File")), Detail(T("Click")), Detail(T("Alert")));
        var click = App.Sounds(pet.Id, PetSoundRole.Click);
        var alert = App.Sounds(pet.Id, PetSoundRole.Notification, PoolKey);
        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            var playing = App.PreviewingSound == file;
            var play = Press(Symbol(playing ? "\uE71A" : "\uE768", 14), () => App.TogglePreview(file, previewRole, pet.Id), T(playing ? "Stop preview" : "Play preview"));
            play.Uid = "play:" + name;
            play.HorizontalAlignment = HorizontalAlignment.Left;
            play.IsEnabled = !App.Settings.SoundsMuted && !App.Settings.Pet(pet.Id).Muted;
            var title = Text(name);
            title.TextWrapping = TextWrapping.NoWrap;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.ToolTip = name;
            yield return Columns(play, title, RoleCheck(name, PetSoundRole.Click, click.Contains(file)), RoleCheck(name, PetSoundRole.Notification, alert.Contains(file)));
        }
    }

    private CheckBox RoleCheck(string name, PetSoundRole role, bool enabled)
    {
        var check = new CheckBox { IsChecked = enabled, Uid = $"{role}:{name}", MinWidth = 0 };
        AutomationProperties.SetName(check, F(role == PetSoundRole.Click ? "Click sound: %@" : "Alert sound: %@", name));
        var key = role == PetSoundRole.Click ? null : PoolKey;
        check.Click += (_, _) =>
        {
            App.ChangeSounds(this, sounds => sounds.SetUsage(check.IsChecked == true, name, pet.Id, role, key));
            // Shows the saved choice again if the change failed.
            check.IsChecked = App.Sounds(pet.Id, role, key).Any(sound => Path.GetFileName(sound) == name);
        };
        return check;
    }
}
