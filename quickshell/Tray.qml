import QtQuick
import Quickshell
import Quickshell.Io

// Keep the platform menu out of the Qt GUI process. The tray host opens it
// directly on primary click, including on compositors without global coordinates.
Scope {
  id: tray
  required property var app

  readonly property string state: JSON.stringify({
    toggle: [app.tr(app.petsHidden || !app.shownIDs.length ? "Show Pets" : "Hide Pets")],
    alerts: [app.tr("Session sound notifications"), app.preferences.alerts],
    mode: [app.tr("Mode")],
    sessions: [app.tr("Follow Agent Sessions"), app.preferences.mode === "sessions"],
    walking: [app.tr("Walk Around"), app.preferences.mode === "walking"],
    manual: [app.tr("Manual Animation"), app.preferences.mode === "manual"],
    settings: [app.tr("Settings…")],
    quit: [app.tr("Quit")],
  })

  function invoke(action) {
    switch (action) {
    case "toggle":
      if (!app.selectedIDs.some(id => app.petsByID[id])) {
        app.setHidden(false);
        app.openSettings(0);
      } else app.setHidden(!app.petsHidden);
      break;
    case "alerts": app.change({ alerts: !app.preferences.alerts }); break;
    case "sessions": case "walking": case "manual": app.setMode(action); break;
    case "settings": app.openSettings(0); break;
    case "quit": app.quit(); break;
    }
  }

  onStateChanged: if (helper.running) helper.write(state + "\n")

  Process {
    id: helper
    command: ["python3", Quickshell.shellPath("tray.py")]
    stdinEnabled: true
    running: true
    onStarted: write(tray.state + "\n")
    stdout: SplitParser { onRead: line => tray.invoke(line) }
    stderr: SplitParser { onRead: line => console.warn("Tray:", line) }
    onExited: code => {
      if (code !== 0) tray.app.notice = tray.app.tr("Tray unavailable. Install PyGObject and libdbusmenu-glib.")
    }
  }
}
