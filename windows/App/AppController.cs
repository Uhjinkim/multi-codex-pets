using System.IO;
using System.Media;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;
using MultiCodexPets.Core;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;
using static MultiCodexPets.Loc;

namespace MultiCodexPets;

internal enum PetSheet { Sounds, Animations, Details }

/// <summary>Holds app state and applies every settings change.</summary>
internal sealed class AppController : IDisposable
{
    public static readonly int[] SizePercents = [50, 75, 100, 125, 150, 175, 200];

    private readonly PetPackageLoader petLoader = new();
    private readonly PetSoundLibrary library;
    private readonly PetCoordinator coordinator;
    private readonly SessionMonitor monitor = new();
    private readonly SessionSoundNotifier notifier;
    private readonly SessionStateChangeTracker sessionChanges = new();
    private readonly SessionNotificationPolicy notificationPolicy = new();
    private readonly WinForms.NotifyIcon tray = new() { Text = "Multi Codex Pets" };
    private readonly Dictionary<string, BitmapSource?> previews = [];
    private Dictionary<string, string> previousAssignments = [];
    private WinForms.ContextMenuStrip? petMenu;
    private SettingsWindow? settingsWindow;
    private Window? sheet;
    private SoundPlayer? clickPlayer, previewPlayer;
    private string? clickPet, previewPet;
    private PetSoundRole previewRole;

    public AppSettings Settings { get; } = AppSettings.Load();
    public List<PetPackage> Pets { get; private set; } = [];
    public List<DetectedAgentSession> Sessions { get; private set; } = [];
    public List<DetectedAgentSession> Unlinked { get; private set; } = [];
    public List<string> Diagnostics { get; private set; } = [];
    public bool DetectionFailed { get; private set; }
    public DateTime? LastCheck { get; private set; }
    public DateTime? LastSuccess { get; private set; }
    public (string Sender, DateTime Time)? LastOrcaMessage { get; private set; }
    public string? PreviewingSound { get; private set; }

    /// <summary>Raised after any state the settings windows show has changed.</summary>
    public event Action? Changed;

    public AppController()
    {
        library = new(petLoader.CodexHome);
        coordinator = new(Settings, PlayClick);
        notifier = new(pet => SoundVolume(pet, PetSoundRole.Notification));
        coordinator.MenuRequested += ShowPetMenu;
        monitor.Updated += HandleScan;
    }

    public void Start(bool showSettings)
    {
        using (var icon = Application.GetResourceStream(new Uri("pack://application:,,,/app.ico"))!.Stream)
            tray.Icon = new Drawing.Icon(icon, WinForms.SystemInformation.SmallIconSize);
        var menu = new WinForms.ContextMenuStrip();
        menu.Opening += (_, opening) => { FillTrayMenu(menu.Items); opening.Cancel = false; };
        tray.ContextMenuStrip = menu;
        tray.MouseClick += (_, click) => { if (click.Button == WinForms.MouseButtons.Left) OpenSettings(); };
        tray.Visible = true;
        RefreshPets();
        ShowPets();
        monitor.Start();
        // Without a pet there is nothing on screen to show that the app is running.
        if (showSettings || SelectedPets.Count == 0) OpenSettings();
    }

    public void Dispose()
    {
        monitor.Stop();
        notifier.Stop();
        StopPreview();
        clickPlayer?.Dispose();
        coordinator.Dispose();
        tray.Dispose();
    }

    private void Update()
    {
        Settings.Save();
        coordinator.Apply();
        Changed?.Invoke();
    }

    // Menus

    private static WinForms.ToolStripMenuItem Item(string text, Action action, bool isChecked = false, bool enabled = true)
    {
        // An ampersand in a pet name would otherwise become a keyboard mnemonic.
        var item = new WinForms.ToolStripMenuItem(text.Replace("&", "&&")) { Checked = isChecked, Enabled = enabled };
        item.Click += (_, _) => action();
        return item;
    }

    private static WinForms.ToolStripMenuItem Submenu(string text, IEnumerable<WinForms.ToolStripItem> items)
    {
        var menu = new WinForms.ToolStripMenuItem(text);
        menu.DropDownItems.AddRange([.. items]);
        return menu;
    }

    private void FillTrayMenu(WinForms.ToolStripItemCollection items)
    {
        items.Clear();
        items.Add(Item(T(coordinator.IsShowing ? "Hide Pets" : "Show Pets"), TogglePets));
        items.Add(Item(T("Session sound notifications"), () => SetSessionSounds(!Settings.SessionSounds), Settings.SessionSounds));
        items.Add(Submenu(T("Mode"), Enum.GetValues<BehaviorMode>().Select(mode => Item(T(mode.Key()), () => SetMode(mode), Settings.Mode == mode))));
        items.Add(new WinForms.ToolStripSeparator());
        items.Add(Item(T("Settings…"), OpenSettings));
        items.Add(new WinForms.ToolStripSeparator());
        items.Add(Item(T("Quit"), Application.Current.Shutdown));
    }

    private void ShowPetMenu(string id)
    {
        if (Pets.Find(pet => pet.Id == id) is not { } pet) return;
        petMenu?.Dispose();
        var menu = petMenu = new WinForms.ContextMenuStrip();
        var session = AssignedSession(id);
        var preference = Settings.Pet(id);
        static string Shorten(string text)
        {
            var line = text.ReplaceLineEndings(" ");
            return (line.Length > 48 ? line[..48] + "…" : line).Replace("&", "&&");
        }
        var name = new WinForms.ToolStripLabel(Shorten(DisplayName(pet))) { ToolTipText = DisplayName(pet) };
        name.Font = new Drawing.Font(name.Font, Drawing.FontStyle.Bold);
        menu.Items.Add(name);
        menu.Items.Add(new WinForms.ToolStripLabel(Shorten(session is null ? T("No connected session") : TitleOf(session)))
            { ToolTipText = session is null ? null : TitleOf(session) });
        if (session is not null)
            menu.Items.Add(new WinForms.ToolStripLabel($"{session.Kind} · {T(session.Activity.Raw())}") { ForeColor = Drawing.SystemColors.GrayText });
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(Item(T("Change Session…"), () => RequestSessionChange(id)));
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(Submenu(T("Pet Size"), SizePercents.Select(percent =>
                Item($"{percent}%", () => SetPet(id, value => value with { Scale = percent / 100.0 }), preference.Scale == percent / 100.0))
            .Prepend(Item(T("Use Shared Size"), () => SetPet(id, value => value with { Scale = null }), preference.Scale is null))));
        menu.Items.Add(Item(T("Lock Position"), () => SetPet(id, value => value with { PositionLocked = !value.PositionLocked }), preference.PositionLocked));
        menu.Items.Add(Item(T("Mute This Pet"), () => SetPet(id, value => value with { Muted = !value.Muted }), preference.Muted));
        if (pet.Version == 2)
        {
            var tracking = Submenu(T("Cursor Tracking"), Enum.GetValues<CursorTracking>().Select(mode =>
                Item(T(mode.Key()), () => SetPet(id, value => value with { CursorTracking = mode }), TrackingFor(id) == mode)));
            tracking.ToolTipText = T("Looks while idle, waiting for input, or completed. Generating, review, failure, dragging, and Reduce Motion take priority.");
            menu.Items.Add(tracking);
        }
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(Item(T("Pet Settings…"), () => ShowSheet(pet, PetSheet.Details)));
        menu.Show(WinForms.Cursor.Position);
        // The menu closes on an outside click only when it owns the foreground.
        Native.SetForegroundWindow(menu.Handle);
    }

    // Windows

    public void OpenSettings()
    {
        if (settingsWindow is null)
        {
            settingsWindow = new(this);
            settingsWindow.Closed += (_, _) => settingsWindow = null;
        }
        settingsWindow.Show();
        if (settingsWindow.WindowState == WindowState.Minimized) settingsWindow.WindowState = WindowState.Normal;
        settingsWindow.Activate();
    }

    public void RequestSessionChange(string id)
    {
        sheet?.Close();
        OpenSettings();
        settingsWindow!.EditAssignment(id);
    }

    public void ShowSheet(PetPackage pet, PetSheet kind)
    {
        sheet?.Close();
        OpenSettings();
        var window = sheet = kind switch
        {
            PetSheet.Sounds => new PetSoundWindow(this, pet) { Owner = settingsWindow },
            PetSheet.Animations => new PetAnimationWindow(this, pet) { Owner = settingsWindow },
            _ => new PetDetailsWindow(this, pet) { Owner = settingsWindow },
        };
        window.Closed += (_, _) => { if (sheet == window) sheet = null; };
        window.Show();
    }

    public static void ShowError(Window owner, string message) =>
        MessageBox.Show(owner, message, "Multi Codex Pets", MessageBoxButton.OK, MessageBoxImage.Warning);

    public static void Open(string target)
    {
        if (!AgentApps.OpenShell(target)) SystemSounds.Beep.Play();
    }

    public static void OpenFolder(Window owner, string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Open(folder);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { ShowError(owner, F("Something went wrong: %@", error.Message)); }
    }

    public void OpenPetFolder(Window owner) => OpenFolder(owner, petLoader.PetsDirectory);

    public void OpenSoundFolder(Window owner, string id)
    {
        if (library.Folder(id) is { } folder) OpenFolder(owner, folder);
    }

    // Pets

    public static string TitleOf(DetectedAgentSession session) => session.Title ?? T("Untitled session");
    public string DisplayName(PetPackage pet) => Settings.Pet(pet.Id).CustomName ?? pet.DisplayName;
    public CursorTracking TrackingFor(string id) =>
        Settings.Pet(id).CursorTracking ?? (Settings.FollowsCursor ? CursorTracking.Always : CursorTracking.Off);

    public List<PetPackage> SelectedPets => [.. Pets.Where(pet => Settings.SelectedPetIds?.Contains(pet.Id) == true)];

    public BitmapSource? Preview(PetPackage pet)
    {
        if (previews.TryGetValue(pet.Id, out var cached)) return cached;
        using var bitmap = PetImages.Sheet(pet);
        return previews[pet.Id] = bitmap is null ? null : PetSprite.Bitmap(PetImages.Cell(bitmap, new(0, 0)));
    }

    public void RefreshPets()
    {
        var defaults = CodexDefaultPetLoader.Load(AgentApps.CodexFolder());
        Pets = [.. defaults.Concat(petLoader.Load(defaults.Select(pet => pet.Id).ToHashSet())).Select(pet =>
            Settings.Pet(pet.Id).DirectionLayout is { } saved && saved.SheetHash == pet.SheetHash()
                ? pet with { DirectionLayout = PetDirectionLayout.From(saved.Cells) } : pet)];
        previews.Clear();
        if (Settings.SelectedPetIds is null && Pets.Count > 0) Settings.SelectedPetIds = [.. Pets.Take(2).Select(pet => pet.Id)];
        if (coordinator.IsShowing)
        {
            coordinator.Hide();
            ShowPets();
        }
        else Update();
    }

    private void ShowPets()
    {
        ResetNotifications();
        var pets = SelectedPets;
        if (pets.Count == 0) coordinator.Hide();
        else coordinator.Show(pets);
        ApplySessions();
        Update();
    }

    private void TogglePets()
    {
        if (!coordinator.IsShowing)
        {
            ShowPets();
            return;
        }
        ResetNotifications();
        coordinator.Hide();
        ApplySessions();
        Update();
    }

    public void SelectPets(IEnumerable<string> ids)
    {
        Settings.SelectedPetIds = [.. ids.Distinct()];
        ShowPets();
    }

    public void TogglePet(string id)
    {
        var ids = Settings.SelectedPetIds ?? [];
        SelectPets(ids.Contains(id) ? ids.Where(value => value != id) : ids.Append(id));
    }

    public void SetPet(string id, Func<PetPreferences, PetPreferences> change)
    {
        Settings.Pets[id] = change(Settings.Pet(id));
        notifier.UpdateVolumes();
        UpdatePreviewVolume();
        UpdateTips();
        Update();
    }

    public void MovePet(string id, ScreenInfo screen)
    {
        coordinator.MoveToScreen(id, screen);
        Update();
    }

    public void RecoverPets()
    {
        coordinator.Recover();
        Update();
    }

    public bool SaveDirectionLayout(PetPackage pet, PetDirectionLayout layout, string hash)
    {
        if (Pets.Find(item => item.Id == pet.Id && item.IsCustom) is not { } current || current.SheetHash() != hash) return false;
        Settings.Pets[pet.Id] = Settings.Pet(pet.Id) with
        {
            DirectionLayout = layout.Equals(new PetDirectionLayout()) ? null : new(hash, layout.Cells),
        };
        RefreshPets();
        return true;
    }

    // Behavior and sessions

    /// <summary>Changes a setting that only needs saving and applying to the pets.</summary>
    public void Set(Action<AppSettings> change)
    {
        change(Settings);
        Update();
    }

    /// <summary>Changes a setting after which alerts must restart from the current session state.</summary>
    private void SetAndRebaseline(Action<AppSettings> change)
    {
        change(Settings);
        ResetNotifications();
        ApplySessions();
        Update();
    }

    public void SetMode(BehaviorMode mode)
    {
        SetAndRebaseline(settings => settings.Mode = mode);
        coordinator.ApplyMode();
    }

    public void SetManualAnimation(AnimationState state)
    {
        Settings.ManualAnimation = state;
        SetMode(BehaviorMode.Manual);
    }

    public void SetSessionAnimation(AgentActivity activity, AnimationState state)
    {
        if (state == activity.DefaultAnimation()) Settings.SessionAnimations.Remove(activity);
        else Settings.SessionAnimations[activity] = state;
        ApplySessions();
        Update();
    }

    public void ResetSessionAnimations()
    {
        Settings.SessionAnimations.Clear();
        ApplySessions();
        Update();
    }

    public void SetSessionSounds(bool enabled) => SetAndRebaseline(settings => settings.SessionSounds = enabled);
    public void SetOrcaMessageSounds(bool enabled) => SetAndRebaseline(settings => settings.OrcaMessageSounds = enabled);

    public void SetNotified(AgentActivity activity, bool enabled) => SetAndRebaseline(settings =>
    {
        if (enabled) settings.NotifiedActivities.Add(activity);
        else settings.NotifiedActivities.Remove(activity);
    });

    public void SetCooldown(double seconds)
    {
        Settings.NotificationCooldown = Math.Clamp(seconds, 0, 60);
        notificationPolicy.Reset();
        Update();
    }

    public void SetRouting(SessionRouting routing)
    {
        if (routing.Mode == RoutingMode.Single && routing.SingleSessionId is null)
            routing = routing with { SingleSessionId = Sessions.FirstOrDefault()?.Id };
        SetAndRebaseline(settings =>
        {
            settings.Routing = routing;
            if (settings.Mode == BehaviorMode.Manual) settings.Mode = BehaviorMode.Sessions;
        });
    }

    public void AssignSession(string sessionId, string? petId)
    {
        var id = sessionId == "automatic" ? null : sessionId;
        if (petId is null)
        {
            SetRouting(Settings.Routing with { Mode = RoutingMode.Single, SingleSessionId = id });
            return;
        }
        Dictionary<string, string> assignments = new(Settings.Routing.SessionIdsByPet);
        if (id is null) assignments.Remove(petId);
        else assignments[petId] = id;
        SetRouting(Settings.Routing with { Mode = RoutingMode.PerPet, SessionIdsByPet = assignments });
    }

    public void RefreshSessions() => monitor.Refresh();

    public void OpenAgentApp(string petId)
    {
        if (AssignedSession(petId) is { } session && !AgentApps.Open(session.Kind)) SystemSounds.Beep.Play();
    }

    private Dictionary<string, DetectedAgentSession> Assignments()
    {
        var pets = SelectedPets.Select(pet => pet.Id).ToArray();
        return pets.Zip(Settings.Routing.Resolve(pets, Sessions)).Where(pair => pair.Second is not null)
            .ToDictionary(pair => pair.First, pair => pair.Second!);
    }

    public DetectedAgentSession? AssignedSession(string petId) => Assignments().GetValueOrDefault(petId);

    private void HandleScan(SessionScan scan)
    {
        List<DetectedAgentSession> linked = [.. (scan.Sessions ?? []).Where(session => session.HasConversationIdentity)];
        List<DetectedAgentSession> unlinked = [.. (scan.Sessions ?? []).Where(session => !session.HasConversationIdentity)];
        LastCheck = DateTime.Now;
        DetectionFailed = scan.Sessions is null;
        if (!DetectionFailed) LastSuccess = LastCheck;
        (Sessions, Unlinked, Diagnostics) = (linked, unlinked, scan.Diagnostics);
        ApplySessions();
        HandleOrcaMessages(scan.Messages);
        Changed?.Invoke();
    }

    private void ResetNotifications()
    {
        sessionChanges.Reset();
        notificationPolicy.Reset();
        notifier.Stop();
        previousAssignments.Clear();
        monitor.ResetMessageBaseline();
    }

    private bool Observes => Settings.Mode != BehaviorMode.Manual && coordinator.IsShowing && !DetectionFailed;
    private bool Alerts => Observes && Settings.SessionSounds && !Settings.SoundsMuted;

    private void ApplySessions()
    {
        var assignments = Assignments();
        if (Settings.Mode == BehaviorMode.Sessions)
            foreach (var pet in SelectedPets)
                coordinator.SetSessionState(pet.Id, Settings.AnimationFor(assignments.GetValueOrDefault(pet.Id)?.Activity));
        monitor.ObservesMessages = Settings.OrcaMessageSounds && Observes;
        if (!Alerts) notifier.Stop();
        foreach (var id in sessionChanges.ChangedPets(assignments, Alerts))
        {
            var activity = assignments[id].Activity;
            if (!Settings.Pet(id).Muted && notificationPolicy.ShouldNotify(id, activity, Settings.NotifiedActivities, Settings.NotificationCooldown))
                notifier.Enqueue(id, library.Sounds(id, PetSoundRole.Notification, activity.Raw()));
        }
        UpdateTips(assignments);
    }

    private void UpdateTips(Dictionary<string, DetectedAgentSession>? assignments = null)
    {
        assignments ??= Assignments();
        foreach (var pet in SelectedPets)
            coordinator.SetTip(pet.Id, assignments.TryGetValue(pet.Id, out var session)
                ? $"{DisplayName(pet)}\n{TitleOf(session)}\n{session.Kind} · {T(session.Activity.Raw())}" : DisplayName(pet));
    }

    private void HandleOrcaMessages(List<OrcaMessageEvent> events)
    {
        var assignments = Assignments().ToDictionary(pair => pair.Key, pair => pair.Value.Id);
        var previous = previousAssignments;
        previousAssignments = assignments;
        if (!Settings.OrcaMessageSounds || events.Count == 0) return;
        if (Sessions.Find(session => session.Id == events[^1].SenderSessionId) is { } sender) LastOrcaMessage = (TitleOf(sender), DateTime.Now);
        if (!Alerts) return;
        var senders = events.Select(message => message.SenderSessionId).ToHashSet();
        foreach (var (id, session) in assignments)
            if (senders.Contains(session) && previous.GetValueOrDefault(id) == session && !Settings.Pet(id).Muted
                && notificationPolicy.ShouldNotify(id, OrcaMessageEvent.SoundKey, Settings.NotificationCooldown))
                notifier.Enqueue(id, library.Sounds(id, PetSoundRole.Notification, OrcaMessageEvent.SoundKey), OrcaMessageEvent.SoundKey);
    }

    // Sounds

    public double SoundVolume(string petId, PetSoundRole role)
    {
        var preference = Settings.Pet(petId);
        return Settings.SoundsMuted || preference.Muted ? 0
            : Math.Clamp(role == PetSoundRole.Click ? Settings.ClickVolume : Settings.AlertVolume, 0, 1) * Math.Clamp(preference.SoundVolume, 0, 1);
    }

    public List<string> Sounds(string petId, PetSoundRole? role = null, string? key = null) => library.Sounds(petId, role, key);

    private void PlayClick(string petId)
    {
        var volume = SoundVolume(petId, PetSoundRole.Click);
        if (volume <= 0) return;
        clickPlayer?.Dispose();
        clickPlayer = library.Sounds(petId, PetSoundRole.Click).Shuffle().Select(sound => SoundPlayer.Play(sound, volume)).FirstOrDefault(player => player is not null);
        clickPet = petId;
    }

    public void SetVolume(PetSoundRole role, double value)
    {
        if (role == PetSoundRole.Click) Settings.ClickVolume = value;
        else Settings.AlertVolume = value;
        notifier.UpdateVolumes();
        UpdatePreviewVolume();
        Update();
    }

    public void SetMuted(bool muted)
    {
        SetAndRebaseline(settings => settings.SoundsMuted = muted);
        UpdatePreviewVolume();
    }

    public void ChangeSounds(Window owner, Action<PetSoundLibrary> change)
    {
        try { change(library); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ArgumentException)
        {
            ShowError(owner, F("Something went wrong: %@", error.Message));
        }
        notifier.Stop();
        Changed?.Invoke();
    }

    public void ImportSounds(Window owner, string petId, PetSoundRole role, string? key)
    {
        var patterns = string.Join(';', PetSoundLibrary.Extensions.Select(extension => "*" + extension));
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = T(role == PetSoundRole.Click ? "Add Click Sounds" : "Add Notification Sounds"),
            Multiselect = true, Filter = $"{T("Audio files")}|{patterns}",
        };
        if (dialog.ShowDialog(owner) != true) return;
        // Validate every file before importing any of them.
        if (dialog.FileNames.FirstOrDefault(file => !SoundPlayer.CanRead(file)) is { } unreadable)
        {
            ShowError(owner, F("Could not play this file: %@", Path.GetFileName(unreadable)));
            return;
        }
        ChangeSounds(owner, sounds => { foreach (var file in dialog.FileNames) sounds.Import(file, petId, role, key); });
    }

    public void TogglePreview(string sound, PetSoundRole role, string petId)
    {
        var stops = PreviewingSound == sound;
        StopPreview();
        if (stops || Settings.SoundsMuted || Settings.Pet(petId).Muted) return;
        previewPlayer = SoundPlayer.Play(sound, SoundVolume(petId, role));
        if (previewPlayer is null)
        {
            SystemSounds.Beep.Play();
            return;
        }
        (PreviewingSound, previewRole, previewPet) = (sound, role, petId);
        previewPlayer.Finished += StopPreview;
        Changed?.Invoke();
    }

    public void StopPreview()
    {
        if (previewPlayer is null) return;
        previewPlayer.Dispose();
        previewPlayer = null;
        PreviewingSound = null;
        Changed?.Invoke();
    }

    private void UpdatePreviewVolume()
    {
        if (clickPet is not null && clickPlayer is not null) clickPlayer.Volume = SoundVolume(clickPet, PetSoundRole.Click);
        if (previewPlayer is null || previewPet is null) return;
        if (Settings.SoundsMuted || Settings.Pet(previewPet).Muted) StopPreview();
        else previewPlayer.Volume = SoundVolume(previewPet, previewRole);
    }
}

internal static class Keys
{
    /// <summary>English text that doubles as the localization key.</summary>
    public static string Key(this BehaviorMode mode) => mode switch
    {
        BehaviorMode.Sessions => "Follow Agent Sessions",
        BehaviorMode.Walking => "Walk Around",
        _ => "Manual Animation",
    };

    public static string Key(this CursorTracking mode) => mode == CursorTracking.WhenShaken ? "When Shaken" : mode.ToString();
    public static string Key(this LabelPosition position) => position == LabelPosition.Hidden ? "Hidden" : $"{position} Pet";
}
