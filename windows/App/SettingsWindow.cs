using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using MultiCodexPets.Core;
using static MultiCodexPets.Loc;

namespace MultiCodexPets;

internal sealed class SettingsWindow : AppWindow
{
    private enum Tab { Pets, Behavior, Sessions }
    private static readonly AgentKind[] KindOrder = [AgentKind.Orca, AgentKind.Claude, AgentKind.Codex, AgentKind.Antigravity];

    private Tab tab = Tab.Pets;
    private string sessionSearch = "";
    private bool showsCompleted;
    private AgentKind? agentFilter;
    private string? assignmentPet;
    /// <summary>Per-pet assignment opened from a pet; saved only once a session is chosen.</summary>
    private bool editingAssignment;
    private string? displayId;

    public SettingsWindow(AppController app) : base(app)
    {
        Title = T("Multi Codex Pets Settings");
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FitDisplay(SystemParameters.WorkArea.Width, SystemParameters.WorkArea.Height);
        var tabs = Segments(Title, new[] { (Tab.Pets, "\uEB51", "Pets"), (Tab.Behavior, "\uE768", "Behavior"), (Tab.Sessions, "\uE756", "Sessions") }
            .Select(item => (item.Item1, (object)Row(8, Symbol(item.Item2), Text(T(item.Item3))), T(item.Item3))), () => tab, value => { tab = value; Refresh(); });
        DockPanel.SetDock(tabs, Dock.Top);
        var pages = new Grid { Margin = new(0, 16, 0, 0) };
        foreach (var (kind, page) in new[] { (Tab.Pets, PetsPage()), (Tab.Behavior, BehaviorPage()), (Tab.Sessions, SessionsPage()) })
        {
            Bind(() => page.Visibility = ShowIf(tab == kind));
            pages.Children.Add(page);
        }
        var body = new DockPanel();
        body.Children.Add(tabs);
        body.Children.Add(pages);
        Content = Page(body, Between(Text(T("Changes apply immediately."), brush: Secondary), Done()));
        LocationChanged += (_, _) => DisplayMayHaveChanged();
    }

    public void EditAssignment(string petId)
    {
        tab = Tab.Sessions;
        assignmentPet = petId;
        editingAssignment = true;
        sessionSearch = "";
        agentFilter = null;
        if (App.AssignedSession(petId)?.Activity == AgentActivity.Completed) showsCompleted = true;
        Refresh();
    }

    private void FitDisplay(double visibleWidth, double visibleHeight)
    {
        var layout = SettingsWindowLayout.For(visibleWidth, visibleHeight);
        (MinWidth, MinHeight) = (layout.MinWidth, layout.MinHeight);
        (Width, Height) = (layout.Width, layout.Height);
        Zoom.ScaleX = Zoom.ScaleY = layout.Scale;
    }

    private void DisplayMayHaveChanged()
    {
        if (WindowState != WindowState.Normal || !IsLoaded) return;
        var origin = Native.WindowOrigin(new WindowInteropHelper(this).Handle);
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var screen = ScreenInfo.Containing(new(origin.X, origin.Y, ActualWidth * dpi, ActualHeight * dpi));
        var previous = displayId;
        displayId = screen.Id;
        if (previous is not null && previous != screen.Id) FitDisplay(screen.WorkArea.Width / screen.Scale, screen.WorkArea.Height / screen.Scale);
    }

    // Pets

    private FrameworkElement PetsPage()
    {
        TextBox search = null!;
        void Find() => AppController.Open(CatalogSearch.PetUrl(search.Text));
        (search, var searchView) = Search(T("Character name or alias"), submit: Find);
        var top = Column(14,
            Between(
                Column(4, Text(T("Choose Your Pets"), 20, bold: true),
                    Live(() => F("%d selected · %d available", App.SelectedPets.Count, App.Pets.Count), 12, Secondary)),
                Row(8, Press(T("Select All"), () => App.SelectPets(App.Pets.Select(pet => pet.Id))), Press(T("Clear"), () => App.SelectPets([])))),
            Column(6, Between(searchView, Press(T("Find on Codex Pets…"), Find)),
                Detail(T("Install a pet from the website, then use Refresh Pets to load it here."))));
        var bottom = Column(12,
            Detail(T("Set click and notification sounds for each pet. Multiple selected sounds play randomly.")),
            Between(Row(0, Press(T("Open Custom Pet Folder…"), () => App.OpenPetFolder(this))),
                Row(8, Press(T("Recover Pets"), App.RecoverPets), Press(T("Refresh Pets"), App.RefreshPets))));
        var list = new StackPanel { Margin = new(0, 14, 0, 14) };
        BindList(list, PetsKey, PetSections);
        return Layout(top, list, bottom);
    }

    private static DockPanel Layout(UIElement top, UIElement list, UIElement bottom)
    {
        var page = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        page.Children.Add(top);
        page.Children.Add(bottom);
        page.Children.Add(Scroll(list));
        return page;
    }

    private int SoundCount(PetPackage pet, PetSoundRole role) => App.Sounds(pet.Id, role).Count;

    private string PetsKey() => string.Join('\n', App.Pets.Select(pet => (pet.Id, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(pet),
        App.DisplayName(pet), App.Settings.SelectedPetIds?.Contains(pet.Id), App.Settings.Pet(pet.Id).PositionLocked, App.Settings.Pet(pet.Id).Muted,
        SoundCount(pet, PetSoundRole.Click), SoundCount(pet, PetSoundRole.Notification)).ToString()));

    private IEnumerable<UIElement> PetSections()
    {
        if (App.Pets.Count == 0) yield return Text(T("No pets found. Open the custom pet folder to add a pet, then refresh."), brush: Secondary);
        foreach (var custom in new[] { false, true })
        {
            var pets = App.Pets.Where(pet => pet.IsCustom == custom).ToArray();
            if (pets.Length == 0) continue;
            var title = Text(T(custom ? "Custom Pets" : "Codex Defaults"), 16, bold: true);
            title.Margin = new(0, 4, 0, 8);
            yield return title;
            var grid = new UniformGrid { Columns = 3, Margin = new(-5, 0, -5, 8) };
            foreach (var pet in pets) grid.Children.Add(PetTile(pet));
            yield return grid;
        }
    }

    private Border PetTile(PetPackage pet)
    {
        var name = App.DisplayName(pet);
        var selected = App.Settings.SelectedPetIds?.Contains(pet.Id) == true;
        var check = new CheckBox
        {
            IsChecked = selected, Uid = "check:" + pet.Id, ToolTip = name, MinWidth = 0,
            Content = new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.Medium },
        };
        AutomationProperties.SetName(check, name);
        check.Click += (_, _) => App.TogglePet(pet.Id);
        var badges = new List<UIElement>();
        void Badge(FrameworkElement badge, string tip) { badge.ToolTip = T(tip); AutomationProperties.SetName(badge, T(tip)); badges.Add(badge); }
        if (App.Settings.Pet(pet.Id).PositionLocked) Badge(Symbol("\uE72E", 12), "Lock Position");
        if (App.Settings.Pet(pet.Id).Muted) Badge(Symbol("\uE74F", 12), "Mute This Pet");
        if (pet.Version == 2) Badge(Text("V2", 12, Accent, bold: true), "Supports cursor tracking");

        // The checkbox offers the same action to the keyboard.
        var picture = Press(PetImage(pet, 84), () => App.TogglePet(pet.Id), F(selected ? "Hide %@" : "Show %@", name));
        picture.Focusable = false;
        picture.HorizontalAlignment = HorizontalAlignment.Stretch;
        picture.Background = Brushes.Transparent;
        picture.BorderThickness = default;

        var actions = new UniformGrid { Rows = 1, Margin = new(-3, 0, -3, 0) };
        foreach (var (kind, glyph, label) in new[]
        {
            (PetSheet.Animations, "\uE768", "Preview animations for %@"), (PetSheet.Sounds, "\uE767", "Sound settings for %@"),
            (PetSheet.Details, "\uE713", "Settings for %@"),
        })
        {
            var button = Press(Symbol(glyph), () => App.ShowSheet(pet, kind), F(label, name));
            button.Uid = $"{kind}:{pet.Id}";
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.Margin = new(3, 0, 3, 0);
            button.Padding = new(4, 6, 4, 6);
            actions.Children.Add(button);
        }
        var tile = new Border
        {
            Child = Column(8, Between(check, Row(6, [.. badges])), picture,
                Detail(F("Click: %d · Alerts: %d", SoundCount(pet, PetSoundRole.Click), SoundCount(pet, PetSoundRole.Notification))), actions),
            Padding = new(12), Margin = new(5), CornerRadius = new(8), BorderThickness = new(selected ? 2 : 1),
        };
        tile.SetResourceReference(Border.BackgroundProperty, Card);
        tile.SetResourceReference(Border.BorderBrushProperty, selected ? Accent : CardLine);
        return tile;
    }

    // Behavior

    private FrameworkElement BehaviorPage()
    {
        var animations = Enum.GetValues<AnimationState>();
        static string Name(AnimationState state) => T(state.DisplayName());
        var manual = Choose(T("Animation"), animations, Name, () => App.Settings.ManualAnimation, App.SetManualAnimation);
        Bind(() => manual.IsEnabled = App.Settings.Mode == BehaviorMode.Manual);
        var restore = Press(T("Restore Default Animations"), App.ResetSessionAnimations);
        Bind(() => restore.IsEnabled = App.Settings.SessionAnimations.Count > 0);

        var states = new WrapPanel();
        foreach (var activity in Enum.GetValues<AgentActivity>().Where(activity => activity != AgentActivity.Unknown))
        {
            var check = Check(T(activity.Raw()), () => App.Settings.NotifiedActivities.Contains(activity), enabled => App.SetNotified(activity, enabled));
            check.Width = 210;
            states.Children.Add(check);
        }
        var alerts = Column(12, Text(T("Notify for"), bold: true), states,
            CooldownSlider(),
            Check(T("Orca message sent"), () => App.Settings.OrcaMessageSounds, App.SetOrcaMessageSounds),
            Detail(T("Notify the sender’s pet for new Orca messages, separately from completion. Choose its sounds in Pets → Sounds → Alert pool.")));
        Bind(() => alerts.Visibility = ShowIf(App.Settings.SessionSounds));

        return Scroll(Column(20,
            Section(T("Animation Behavior"),
                Between(Text(T("Mode")), Choose(T("Mode"), Enum.GetValues<BehaviorMode>(), mode => T(mode.Key()), () => App.Settings.Mode, App.SetMode)),
                Between(Text(T("Animation")), manual),
                Detail(T("Choose Manual Animation to play a fixed animation. Session assignments are in Sessions."))),
            Section(T("Global Volume — All Pets"), GlobalVolume()),
            Section(T("Session Animations"),
                [Detail(T("Choose the animation each session state plays for all pets.")),
                .. Enum.GetValues<AgentActivity>().Select(activity => Between(Text(T(activity.Raw())),
                    Choose(T(activity.Raw()), animations, Name, () => App.Settings.AnimationFor(activity), state => App.SetSessionAnimation(activity, state)))),
                Row(0, restore)]),
            Section(T("Pet Appearance"),
                Column(6,
                    Check(T("Default cursor tracking for V2 pets"), () => App.Settings.FollowsCursor, value => App.Set(settings => settings.FollowsCursor = value)),
                    Detail(T("Applies to pets without a cursor tracking override. Change each V2 pet in its options menu.")),
                    Detail(T("Looks while idle, waiting for input, or completed. Generating, review, failure, dragging, and Reduce Motion take priority.")),
                    ReduceMotionLink()),
                Slide(T("Shared Pet Size"), 0.5, 2, 0.05, () => App.Settings.Scale, value => App.Set(settings => settings.Scale = value), Percent),
                Row(8, [.. new[] { 75, 100, 125, 150 }.Select(percent => Press($"{percent}%", () => App.Set(settings => settings.Scale = percent / 100.0)))])),
            Section(T("Session Alerts"),
                Column(6, Check(T("Session sound notifications"), () => App.Settings.SessionSounds, App.SetSessionSounds),
                    Detail(T("Assigned visible pets notify in session and walking modes. Choose alert sounds in Pets."))),
                alerts)));
    }

    private UIElement CooldownSlider()
    {
        var slider = new Slider { Minimum = 0, Maximum = 60, TickFrequency = 1, SmallChange = 1, LargeChange = 5, IsSnapToTickEnabled = true, IsMoveToPointEnabled = true };
        var updating = false;
        Bind(() => { updating = true; slider.Value = App.Settings.NotificationCooldown; updating = false; });
        slider.ValueChanged += (_, change) => { if (!updating) App.SetCooldown(change.NewValue); };
        string Label() => F("Repeat quiet time: %d sec", (int)App.Settings.NotificationCooldown);
        Bind(() => AutomationProperties.SetName(slider, Label()));
        return Column(4, Live(Label), slider);
    }

    // Sessions

    private RoutingMode ShownMode => editingAssignment ? RoutingMode.PerPet : App.Settings.Routing.Mode;

    private string? TargetPet => App.SelectedPets.Find(pet => pet.Id == assignmentPet)?.Id
        ?? (editingAssignment ? null : App.SelectedPets.FirstOrDefault()?.Id);

    private string? AssignedId
    {
        get
        {
            var routing = App.Settings.Routing;
            if (editingAssignment && routing.Mode != RoutingMode.PerPet) return TargetPet is { } pet ? App.AssignedSession(pet)?.Id : null;
            return ShownMode switch
            {
                RoutingMode.PerPet => TargetPet is { } target ? routing.SessionIdsByPet.GetValueOrDefault(target) : null,
                RoutingMode.Single => routing.SingleSessionId,
                _ => null,
            };
        }
    }

    private string AssignmentSummary()
    {
        if (ShownMode == RoutingMode.Automatic) return T("Sessions are distributed automatically across agent types.");
        return AssignedId switch
        {
            "idle" => T("Assigned: Idle"),
            null => T("Assigned: Automatic"),
            var id => App.Sessions.Find(session => session.Id == id) is { } session
                ? F("Assigned: %@", AppController.TitleOf(session)) : T("Assigned session unavailable — Idle"),
        };
    }

    private void Assign(string id)
    {
        if (ShownMode == RoutingMode.PerPet)
        {
            if (TargetPet is not { } pet) return;
            editingAssignment = false;
            App.AssignSession(id, pet);
        }
        else App.AssignSession(id, null);
    }

    private bool IsListed(DetectedAgentSession session) => showsCompleted || session.Activity != AgentActivity.Completed;

    private List<DetectedAgentSession> FilteredSessions() => [.. App.Sessions.Where(session =>
        (agentFilter is null || session.Kind == agentFilter) && IsListed(session)
        && (sessionSearch.Length == 0 || new[] { session.Title ?? "", session.Kind.ToString(), session.Agent.ToString(), T(session.Activity.Raw()) }
            .Any(text => text.Contains(sessionSearch, StringComparison.CurrentCultureIgnoreCase))))];

    private FrameworkElement SessionsPage()
    {
        var pets = new StackPanel();
        BindList(pets, () => $"{TargetPet}\n{string.Join('\n', App.SelectedPets.Select(pet => pet.Id + App.DisplayName(pet)))}", () =>
        {
            var selected = App.SelectedPets;
            var box = new ComboBox
            {
                MinWidth = 200, Uid = "target", SelectedIndex = selected.FindIndex(pet => pet.Id == TargetPet),
                ItemsSource = selected.Select(App.DisplayName).ToArray(),
            };
            AutomationProperties.SetName(box, T("Assign to"));
            box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) { assignmentPet = selected[box.SelectedIndex].Id; Refresh(); } };
            return [selected.Count == 0 ? Text(T("No pets selected"), brush: Secondary) : box];
        });
        var target = new WrapPanel();
        foreach (var element in new UIElement[] { Text(T("Assign to")), pets, Press(T("Automatic"), () => Assign("automatic")), Press(T("Idle"), () => Assign("idle")) })
            target.Children.Add(new Border { Child = element, Padding = new(0, 0, 8, 4) });
        Bind(() => { target.Visibility = ShowIf(ShownMode == RoutingMode.PerPet); target.IsEnabled = TargetPet is not null; });

        var summary = Live(AssignmentSummary, 12, Secondary);
        summary.ToolTip = T("Assignments are restored by conversation identity. Missing sessions remain Idle.");
        var enable = Press(T("Enable Session Mode"), () => App.SetMode(BehaviorMode.Sessions));
        Bind(() => enable.Visibility = ShowIf(App.Settings.Mode != BehaviorMode.Sessions));

        var (search, searchView) = Search(T("Search sessions"), text => { if (sessionSearch != text) { sessionSearch = text; Refresh(); } });
        Bind(() => { if (search.Text != sessionSearch) search.Text = sessionSearch; });
        var completed = new CheckBox { MinWidth = 0 };
        completed.Click += (_, _) => { showsCompleted = completed.IsChecked == true; Refresh(); };
        Bind(() =>
        {
            completed.IsChecked = showsCompleted;
            completed.Content = F("Completed (%d)", App.Sessions.Count(session => session.Activity == AgentActivity.Completed));
        });

        var failed = Text(T("Session detection unavailable. Please try again."), brush: Secondary);
        Bind(() => failed.Visibility = ShowIf(App.DetectionFailed));

        var list = new StackPanel { Margin = new(0, 12, 0, 12) };
        BindList(list, () => $"{AssignedId}\n{ShownMode}\n{TargetPet}\n{App.Sessions.Count}\n{string.Join('\n', FilteredSessions())}", SessionGroups);

        var mode = Segments(T("Assignment"), new[] { (RoutingMode.Automatic, "Automatic"), (RoutingMode.Single, "One Session"), (RoutingMode.PerPet, "Per Pet") }
            .Select(item => (item.Item1, (object)T(item.Item2), T(item.Item2))), () => ShownMode, value =>
            {
                editingAssignment = false;
                App.SetRouting(App.Settings.Routing with { Mode = value });
            });

        return Layout(
            Column(12,
                Between(Column(4, Text(T("Agent Sessions"), 20, bold: true), Live(() => F("%d conversations detected", App.Sessions.Count), 12, Secondary)),
                    Press(Symbol("\uE72C"), App.RefreshSessions, T("Refresh Sessions"))),
                mode, target, Between(summary, enable), Between(searchView, completed), KindFilters(), failed),
            list, SessionStatus());
    }

    private WrapPanel KindFilters()
    {
        var filters = new WrapPanel { Margin = new(-2, 0, 0, 0) };
        foreach (var kind in KindOrder.Cast<AgentKind?>().Prepend(null))
        {
            var name = kind?.ToString() ?? T("All");
            var count = Text("", 12);
            var label = Text(name, 12);
            var button = new RadioButton
            {
                GroupName = "agents", Margin = new(2), Padding = new(10, 6, 10, 6),
                Content = kind is { } brand ? Row(6, BrandIcon(brand, 16), label, count) : Row(6, label, count),
            };
            button.SetResourceReference(StyleProperty, typeof(ToggleButton));
            FollowSelection(button);
            button.Click += (_, _) => { agentFilter = kind; Refresh(); };
            Bind(() =>
            {
                button.IsChecked = agentFilter == kind;
                count.Text = App.Sessions.Count(session => (kind is null || session.Kind == kind) && IsListed(session)).ToString();
                AutomationProperties.SetName(button, $"{name} {count.Text}");
            });
            filters.Children.Add(button);
        }
        return filters;
    }

    private IEnumerable<UIElement> SessionGroups()
    {
        var sessions = FilteredSessions();
        if (sessions.Count == 0)
        {
            var empty = Text(T(App.Sessions.Count == 0 ? "No agent sessions found. Start an agent to see it here."
                : "No matching sessions. Try another search or show completed sessions."), brush: Secondary);
            empty.TextAlignment = TextAlignment.Center;
            empty.Margin = new(0, 32, 0, 32);
            yield return empty;
        }
        foreach (var kind in KindOrder)
        {
            var group = sessions.Where(session => session.Kind == kind).ToArray();
            if (group.Length == 0) continue;
            var rows = new List<UIElement> { Row(8, BrandIcon(kind, 22), Text(kind.ToString(), 16, bold: true), Text(group.Length.ToString(), brush: Secondary)) };
            foreach (var activity in group.GroupBy(session => session.Activity).OrderBy(activity => activity.Key))
            {
                rows.Add(Row(6, Symbol(ActivityGlyph(activity.Key), 12), Detail(T(activity.Key.Raw()))));
                rows.AddRange(activity.Select(SessionRow));
            }
            var card = Section(null, Column(8, [.. rows]));
            card.Margin = new(0, 0, 0, 12);
            yield return card;
        }
    }

    private Button SessionRow(DetectedAgentSession session)
    {
        var title = AppController.TitleOf(session);
        var lines = new List<UIElement>
        {
            Text(title),
            Detail(session.Pid is { } pid ? $"{session.Agent} · PID {pid}" : F("%@ · Orca conversation", session.Agent)),
        };
        if (session.Activity == AgentActivity.Unknown && !string.IsNullOrEmpty(session.RawActivity))
            lines.Add(Detail(F("Unrecognized provider state: %@", session.RawActivity)));
        FrameworkElement content = Column(4, [.. lines]);
        if (session.HostedByOrca) content = Row(10, BrandIcon(session.Agent, 20), content);
        var assigned = AssignedId == session.Id;
        if (assigned) content = Between(content, Symbol("\uE73E"));
        var button = Press(content, () => Assign(session.Id));
        AutomationProperties.SetName(button, F("Assign %@", title) + (assigned ? $", {T("Assigned")}" : ""));
        button.Uid = session.Id;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Padding = new(12, 8, 12, 8);
        button.IsEnabled = ShownMode != RoutingMode.PerPet || TargetPet is not null;
        if (assigned) button.SetResourceReference(BorderBrushProperty, Accent);
        return button;
    }

    private static string ActivityGlyph(AgentActivity activity) => activity switch
    {
        AgentActivity.Running => "\uE768",
        AgentActivity.Monitoring => "\uE7B3",
        AgentActivity.Interrupted => "\uE71A",
        AgentActivity.Approval => "\uE7C9",
        AgentActivity.Waiting => "\uE769",
        AgentActivity.Completed => "\uE73E",
        AgentActivity.Failed => "\uE783",
        _ => "\uE897",
    };

    private UIElement SessionStatus()
    {
        var orca = Live(() => App.LastOrcaMessage is { } message ? F("Orca message detected: %@ · %@", message.Sender, message.Time.ToString("T")) : "", 12, Secondary);
        Bind(() => orca.Visibility = ShowIf(App.LastOrcaMessage is not null));
        var details = new StackPanel();
        BindList(details, () => string.Join('\n', App.Diagnostics.Concat(App.Unlinked.Select(process => process.Id)).Append(App.LastSuccess?.ToString("T") ?? "")), () =>
        {
            List<string> lines = [.. App.Diagnostics.Select(T)];
            if (App.LastSuccess is { } success) lines.Add(F("Last successful check: %@", success.ToString("T")));
            if (App.Unlinked.Count > 0)
            {
                lines.Add(F("%d processes without a linked conversation", App.Unlinked.Count));
                lines.Add(T("Background services and launchers are not assignable sessions."));
                lines.AddRange(App.Unlinked.Select(process => $"{process.Agent} · PID {process.Pid}"));
            }
            return lines.Select(Detail);
        });
        var scroll = Scroll(details);
        scroll.MaxHeight = 140;
        var expander = new Expander { Header = T("Detection details"), Content = scroll };
        Bind(() => expander.Visibility = ShowIf(App.Diagnostics.Count + App.Unlinked.Count > 0));
        return Column(8, Live(() => App.LastCheck is { } time ? F("Last checked: %@", time.ToString("T")) : "", 12, Secondary), orca, expander);
    }
}
