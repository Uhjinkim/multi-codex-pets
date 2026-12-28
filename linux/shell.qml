import QtQuick
import Quickshell
import Quickshell.Io
import Quickshell.Wayland
import "logic.js" as Logic

ShellRoot {
  id: root

  property var preferences: Logic.parseSettings("")
  property string loadError
  property string settingsError
  property string notice  // last failed action, shown in the settings window
  property var pets: []
  property string petFolder
  property var sessions: []
  property var unlinked: []
  property var diagnostics: []
  property bool detectionFailed: false
  property var lastCheck: null
  property var lastSuccess: null
  property var lastMessage: null  // { sender, at }
  property bool petsHidden: false
  property bool settingsOpen: false
  property int settingsTab: 0
  property var sheet: null  // { kind, petID }
  property string requestedPet  // pet whose session is being chosen
  property var menu: null  // { pet, screen, x, y }

  readonly property string settingsPath:
    (Quickshell.env("XDG_STATE_HOME") || Quickshell.env("HOME") + "/.local/state")
    + "/multi-codex-pets/settings.json"
  readonly property string backendPath: Quickshell.shellPath("backend.py")
  property var translations: ({})

  readonly property var petsByID: pets.reduce((table, pet) => Object.assign(table, { [pet.id]: pet }), {})
  readonly property var selectedIDs: preferences.selected ?? pets.slice(0, 2).map(pet => pet.id)
  // Strings only notify when they really change, which keeps pets alive across preferences edits.
  readonly property string shownKey: JSON.stringify(
    petsHidden ? [] : pets.map(pet => pet.id).filter(id => selectedIDs.includes(id)))
  readonly property var shownIDs: JSON.parse(shownKey)
  readonly property var assigned: Logic.assignSessions(preferences.routing, shownIDs, sessions)
  readonly property var petStates: Array.from(petVariants.instances)

  property string displayMode
  readonly property bool windowed: displayMode === "window"
  readonly property bool globalCursor: displayMode === "hyprland"
  readonly property bool cursorAvailable: globalCursor || windowed
  readonly property var windowArea: ({
    name: "Multi Codex Pets", x: 0, y: 0,
    width: petWindow.item?.width || 640, height: petWindow.item?.height || 480,
  })

  // Generic layers use the compositor's configured usable size. Hyprland supplies
  // exact insets, allowing global coordinates even across mixed-scale outputs.
  readonly property string areasKey: JSON.stringify(windowed ? [windowArea] :
    Array.from(Quickshell.screens).map(screen => {
      const [left, top, right, bottom] = hyprAreas.item?.reserved(screen) ?? [0, 0, 0, 0];
      const panel = displayMode === "layer"
        ? Array.from(overlays.instances).find(item => item.modelData === screen) : null;
      return {
        name: screen.name, x: screen.x + left, y: screen.y + top,
        width: panel?.width || screen.width - left - right,
        height: panel?.height || screen.height - top - bottom,
      };
    }))
  readonly property var areas: JSON.parse(areasKey)

  LazyLoader {
    id: hyprAreas
    source: Qt.resolvedUrl("HyprlandAreas.qml")
    active: root.globalCursor
  }

  Process {
    id: displayProbe
    command: ["python3", root.backendPath, "display"]
    onRunningChanged: if (!running) Qt.callLater(() => {
      if (!root.displayMode) {
        root.displayMode = "window";
        petLoader.failed();
      }
    })
    stdout: StdioCollector {
      onStreamFinished: {
        const mode = text.trim();
        root.displayMode = Qt.platform.pluginName.startsWith("wayland") && ["hyprland", "layer"].includes(mode)
          ? mode : "window";
        root.refreshPets();
      }
    }
  }

  readonly property bool watchesMessages: preferences.orcaMessages && preferences.mode !== "manual"
    && shownIDs.length > 0 && !detectionFailed
  // Alerts start over from the current state whenever one of these changes.
  readonly property string alertContext: JSON.stringify(
    [preferences.mode, preferences.alerts, preferences.orcaMessages, preferences.muted, preferences.notify, shownKey])

  function tr(key: string, ...values): string {
    let index = 0;
    return (translations[key] ?? key).replace(/%[@d]/g, () => values[index++]);
  }

  function change(values) {
    preferences = Object.assign({}, preferences, values);
    if (!settingsError) saveTimer.restart();
  }

  function changePet(id: string, values) {
    const pet = Object.assign({}, preferences.pets[id], values);
    change({ pets: Object.assign({}, preferences.pets, { [id]: pet }) });
  }

  /// Walking pets only have a position to keep when they go away.
  function rememberPositions() {
    const saved = Object.assign({}, preferences.pets);
    for (const pet of petStates) saved[pet.petID] = Object.assign({}, saved[pet.petID], pet.position());
    change({ pets: saved });
  }

  function setHidden(hidden: bool) {
    if (hidden) rememberPositions();
    menu = null;
    petsHidden = hidden;
  }

  function select(ids) {
    rememberPositions();
    change({ selected: ids });
  }

  function toggleSelected(id: string) {
    select(selectedIDs.includes(id) ? selectedIDs.filter(other => other !== id) : [...selectedIDs, id]);
  }

  function setMode(mode: string) {
    rememberPositions();
    change({ mode });
  }

  /// Choosing sessions turns session mode on, except that walking pets keep walking.
  function route(values) {
    change({
      routing: Object.assign({}, preferences.routing, values),
      mode: preferences.mode === "walking" ? "walking" : "sessions",
    });
  }

  function setMuted(id: string, muted: bool) {
    changePet(id, { muted });
    if (!muted) return;
    alerts.cancel(id);
    if (preview.petID === id) preview.cancel();
  }

  function setMutedAll(muted: bool) {
    change({ muted });
    if (muted) preview.cancel();
  }

  function petName(id: string): string {
    return preferences.pets[id]?.name || petsByID[id]?.name || id;
  }

  function sessionName(session): string {
    return session?.title || tr(session ? "Untitled session" : "No connected session");
  }

  function petVolume(id: string): real {
    const pet = preferences.pets[id];
    return preferences.muted || pet?.muted ? 0 : pet?.volume ?? 1;
  }

  /// The saved frame arrangement, unless the sheet was replaced since.
  function petCells(id: string): var {
    const saved = preferences.pets[id]?.direction;
    return saved && saved.hash === petsByID[id]?.hash && Logic.validCells(saved.cells) ? saved.cells : null;
  }

  function openSettings(tab: int) {
    menu = null;
    sheet = null;
    requestedPet = "";
    settingsTab = tab;
    settingsOpen = true;
  }

  function openSheet(kind: string, petID: string) {
    openSettings(0);
    sheet = { kind, petID };
  }

  function requestSession(petID: string) {
    openSettings(2);
    requestedPet = petID;
  }

  function openAgentApp(session) {
    // Plain "orca" is the GNOME screen reader.
    const names = {
      Orca: ["orca-ide", "com.stablyai.orca"], Codex: ["codex-desktop", "com.openai.codex", "codex"],
      Claude: ["claude-desktop", "com.anthropic.claudefordesktop", "claude"],
      Antigravity: ["antigravity", "com.google.antigravity"],
    }[session.kind];
    const entry = names.reduce((found, name) => found ?? DesktopEntries.byId(name), null);
    notice = entry ? "" : tr("The app for this session was not found.");
    if (entry) entry.execute();
    else openSettings(2);
  }

  function openFolder(path: string) {
    Quickshell.execDetached(["sh", "-c", 'mkdir -p "$1" && xdg-open "$1"', "sh", path]);
  }

  function refreshPets() {
    if (!displayMode) return;
    if (petLoader.running) petLoader.pending = true;
    else petLoader.running = true;
  }

  /// Runs backend edits one after another, then reloads the pets.
  function edit(...command) {
    editor.queue = [...editor.queue, command];
    editor.next();
  }

  function quit() {
    rememberPositions();
    Qt.quit();
  }

  function evaluateAlerts(senders) {
    const enabled = preferences.mode !== "manual" && preferences.alerts && !preferences.muted
      && shownIDs.length > 0 && !detectionFailed;
    if (!enabled) {
      alerts.reset();
      return;
    }
    const now = Date.now() / 1000;
    for (const id of alerts.notifier.changed(assigned, preferences.notify, preferences.cooldown, now))
      alerts.add(id, assigned[id].activity);
    if (preferences.orcaMessages)
      for (const id of alerts.notifier.messages(assigned, senders, preferences.cooldown, now))
        alerts.add(id, Logic.ORCA_MESSAGE);
  }

  onAlertContextChanged: {
    alerts.reset();
    evaluateAlerts([]);
  }
  onWatchesMessagesChanged: sessionWatcher.sendMode()

  // One alert at a time; a newer alert replaces the same pet's waiting one.
  QtObject {
    id: alerts
    readonly property var notifier: Logic.createNotifier()
    property var queue: []
    property string playing

    function add(id: string, key: string) {
      const urls = Logic.alertSounds(root.petsByID[id], key).map(sound => sound.url);
      if (!urls.length || !root.petVolume(id) || !root.preferences.alertVolume) return;
      const message = key === Logic.ORCA_MESSAGE;
      queue = [...queue.filter(item => item.id !== id || item.message !== message), { id, message, urls }];
      if (!playing) next();
    }
    function next() {
      const item = queue[0];
      playing = item?.id ?? "";
      if (!item) return;
      queue = queue.slice(1);
      alertPlayer.playAny(item.urls);
    }
    function cancel(id: string) {
      queue = queue.filter(item => item.id !== id);
      if (playing !== id) return;
      alertPlayer.cancel();
      next();
    }
    function reset() {
      notifier.reset();
      queue = [];
      playing = "";
      alertPlayer.cancel();
    }
  }

  SoundPlayer {
    id: alertPlayer
    volume: root.preferences.alertVolume * root.petVolume(alerts.playing)
    onFinished: alerts.next()
  }

  readonly property SoundPlayer preview: SoundPlayer {
    property string petID
    property string role: "click"
    property string url
    volume: root.petVolume(petID) * (role === "click" ? root.preferences.clickVolume : root.preferences.alertVolume)
    onFinished: url = ""

    function toggle(newPet: string, newURL: string, newRole: string) {
      const stops = url === newURL;
      stopPreview();
      if (stops) return;
      petID = newPet;
      role = newRole;
      url = newURL;
      playAny([newURL]);
    }
    function stopPreview() {
      cancel();
      url = "";
    }
  }

  FileView {
    id: koreanFile
    path: Quickshell.shellPath("ko.strings")
    blockLoading: true
  }

  FileView {
    id: settingsFile
    path: root.settingsPath
    blockLoading: true
    printErrors: false  // missing on first launch
    onSaveFailed: error => console.error("Could not save settings:", error)
  }

  Timer {
    id: saveTimer
    interval: 300
    onTriggered: settingsFile.setText(JSON.stringify(root.preferences, null, 2))
  }

  Component.onCompleted: {
    if (Qt.locale().name.startsWith("ko"))
      translations = Object.assign(Logic.parseStrings(koreanFile.text()), Logic.KOREAN);
    try {
      preferences = Logic.parseSettings(settingsFile.text());
    } catch (error) {
      settingsError = tr("The settings file is damaged, so changes will not be saved: %@", settingsPath);
      console.error(settingsError, error);
    }
    displayProbe.running = true;
  }

  Component.onDestruction: {
    if (saveTimer.running) {
      settingsFile.blockWrites = true;
      settingsFile.setText(JSON.stringify(preferences, null, 2));
    }
  }

  Process {
    id: petLoader
    property bool loadedOnce: false
    property bool pending: false
    property bool startedHelper: false
    onStarted: startedHelper = true
    command: ["python3", root.backendPath, "pets"]

    function failed() {
      root.loadError = root.tr("Could not load pets. Check Python and the pet folder, then refresh.");
      if (!loadedOnce) root.openSettings(0);
    }

    stderr: SplitParser { onRead: line => console.warn("Pet loader:", line) }
    stdout: StdioCollector {
      onStreamFinished: {
        let result;
        try {
          result = JSON.parse(text);
          if (!Array.isArray(result.pets)) throw new Error("Missing pet list");
        } catch (error) {
          petLoader.failed();
          return;
        }
        const ids = result.pets.map(pet => pet.id);
        root.menu = null;
        if (root.sheet && !ids.includes(root.sheet.petID)) root.sheet = null;
        if (!ids.includes(root.requestedPet)) root.requestedPet = "";
        if (!ids.includes(root.preview.petID)) root.preview.stopPreview();
        root.loadError = "";
        root.petFolder = result.folder;
        root.pets = result.pets;
        if (!petLoader.loadedOnce && !root.shownIDs.length) root.openSettings(0);
        petLoader.loadedOnce = true;
      }
    }
    onExited: code => { if (code !== 0) failed(); }
    onRunningChanged: {
      if (running) {
        startedHelper = false;
        return;
      }
      if (!startedHelper) failed();
      if (pending) {
        pending = false;
        Qt.callLater(root.refreshPets);
      }
    }
  }

  Process {
    id: editor
    property var queue: []
    property bool busy: false
    function next() {
      if (busy || !queue.length) return;
      busy = true;
      const command = queue[0];
      queue = queue.slice(1);
      editorErrors.failed = "";
      exec(["python3", root.backendPath, ...command]);
    }
    stderr: SplitParser {
      id: editorErrors
      property string failed
      onRead: line => failed = line
    }
    onExited: code => {
      root.notice = code ? editorErrors.failed : "";
      if (!queue.length) root.refreshPets();
    }
    onRunningChanged: {
      if (running) return;
      busy = false;
      Qt.callLater(next);
    }
  }

  Process {
    id: sessionWatcher
    function sendMode() {
      if (running) write(root.watchesMessages ? "messages on\n" : "messages off\n");
    }
    command: ["python3", root.backendPath, "watch"]
    running: true
    stdinEnabled: true
    stdout: SplitParser {
      onRead: line => {
        const result = JSON.parse(line);
        root.lastCheck = new Date();
        root.detectionFailed = result.failed ?? false;
        if (!root.detectionFailed) root.lastSuccess = root.lastCheck;
        const update = (name, value) => {
          if (JSON.stringify(root[name]) !== JSON.stringify(value)) root[name] = value;
        };
        update("diagnostics", result.diagnostics);
        update("unlinked", result.unlinked ?? []);
        update("sessions", result.sessions ?? []);
        const senders = result.senders ?? [];
        const sender = root.sessions.find(session => session.id === senders[senders.length - 1]);
        if (sender) root.lastMessage = { sender: root.sessionName(sender), at: root.lastCheck };
        root.evaluateAlerts(senders);
      }
    }
    onStarted: sendMode()
    // A missing python3 never reports `exited`, only that it is not running.
    onRunningChanged: {
      if (running) return;
      root.sessions = [];
      root.detectionFailed = true;
      root.diagnostics = ["The pet helper stopped. Check that python3 is installed."];
      restartTimer.start();
    }
  }

  function refreshSessions() {
    if (sessionWatcher.running) sessionWatcher.write("refresh\n");
  }

  Timer {
    id: restartTimer
    interval: 5000
    onTriggered: sessionWatcher.running = true
  }

  function resetGaze() {
    for (const pet of petStates) pet.resetGaze();
  }

  Process {
    id: cursorWatcher
    readonly property bool wanted: root.globalCursor && root.petStates.some(pet => pet.tracksCursor)
    command: ["python3", root.backendPath, "cursor"]
    running: wanted && !cursorRetry.running
    onRunningChanged: {
      if (running) return;
      root.resetGaze();
      if (wanted) cursorRetry.restart();
    }
    stdout: SplitParser {
      onRead: line => {
        const [x, y] = line.split(" ").map(Number);
        for (const pet of root.petStates) pet.lookAt(x, y);
      }
    }
  }

  Timer {
    id: cursorRetry
    interval: 2000
  }

  IpcHandler {
    target: "pets"
    function settings(): void { root.openSettings(0); }
    function toggle(): void { root.setHidden(!root.petsHidden); }
    function refresh(): void { root.refreshPets(); }
    function quit(): void { root.quit(); }
  }

  Variants {
    id: petVariants
    model: root.shownIDs
    PetState { app: root }
  }

  Timer {
    property real last: 0
    interval: 33
    repeat: true
    running: root.preferences.mode === "walking" && root.petStates.some(pet => !pet.locked)
    onRunningChanged: last = 0
    onTriggered: {
      const now = Date.now() / 1000;
      const elapsed = last ? Math.min(now - last, 0.1) : 0;
      last = now;
      for (const pet of root.petStates) pet.walk(elapsed, now);
    }
  }

  // Every monitor draws all pets at global positions, so a pet can be dragged across monitors.
  Variants {
    id: overlays
    model: root.displayMode && !root.windowed ? Quickshell.screens : []

    PanelWindow {
      id: overlay
      required property var modelData
      readonly property bool showsMenu: root.menu !== null && root.menu.screen === modelData.name

      screen: modelData
      visible: root.shownIDs.length > 0
      color: "transparent"
      exclusionMode: root.globalCursor ? ExclusionMode.Ignore : ExclusionMode.Normal
      exclusiveZone: 0
      WlrLayershell.layer: WlrLayer.Overlay
      WlrLayershell.namespace: "multi-codex-pets"
      anchors { left: true; right: true; top: true; bottom: true }

      // Clicks pass through everywhere except the pets, or anywhere to close an open menu.
      mask: Region {
        width: overlay.showsMenu ? overlay.width : 0
        height: overlay.showsMenu ? overlay.height : 0
        regions: petRegions.instances
      }

      Variants {
        id: petRegions
        model: root.preferences.clickThrough ? [] : root.petStates
        Region {
          shape: RegionShape.Ellipse
          required property var modelData
          x: Math.round(modelData.x - overlay.modelData.x)
          y: Math.round(modelData.y - overlay.modelData.y)
          width: Math.round(modelData.width)
          height: Math.round(modelData.height)
        }
      }

      PetStage {
        anchors.fill: parent
        app: root
        area: overlay.modelData
      }
    }
  }

  // Without layer-shell the compositor owns window placement and pointer focus.
  LazyLoader {
    id: petWindow
    active: root.windowed && root.shownIDs.length > 0
    FloatingWindow {
      title: "Multi Codex Pets"
      implicitWidth: 640
      implicitHeight: 480
      minimumSize: Qt.size(320, 360)
      color: "#24262d"
      onClosed: Qt.callLater(() => root.setHidden(true))

      PetStage {
        anchors.fill: parent
        app: root
        area: root.windowArea
        HoverHandler {
          id: pointer
          onHoveredChanged: if (!hovered) root.resetGaze()
        }
        Timer {
          interval: 33
          repeat: true
          running: pointer.hovered && root.petStates.some(pet => pet.tracksCursor)
          onTriggered: {
            const point = pointer.point.position;
            for (const pet of root.petStates) pet.lookAt(point.x, point.y);
          }
        }
      }
    }
  }

  Tray { app: root }

  LazyLoader {
    active: root.settingsOpen
    SettingsWindow { app: root }
  }
}
