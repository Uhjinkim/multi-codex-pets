import QtQuick
import Qt.labs.platform

/// Tray icon with the same menu as the macOS menu bar item. Needs a tray host such as Waybar.
SystemTrayIcon {
  id: tray
  required property var app

  visible: true
  tooltip: "Multi Codex Pets"
  icon.source: Qt.resolvedUrl("icon.png")
  onActivated: reason => {
    if (reason !== SystemTrayIcon.Context) app.openSettings(0);
  }

  menu: Menu {
    MenuItem {
      text: tray.app.tr(tray.app.petsHidden || !tray.app.shownIDs.length ? "Show Pets" : "Hide Pets")
      onTriggered: tray.app.setHidden(!tray.app.petsHidden)
    }
    MenuItem {
      text: tray.app.tr("Session sound notifications")
      checkable: true
      checked: tray.app.settings.alerts
      onTriggered: tray.app.change({ alerts: !tray.app.settings.alerts })
    }
    Menu {
      title: tray.app.tr("Mode")
      MenuItemGroup { id: modes }
      MenuItem {
        group: modes
        text: tray.app.tr("Follow Agent Sessions")
        checkable: true
        checked: tray.app.settings.mode === "sessions"
        onTriggered: tray.app.setMode("sessions")
      }
      MenuItem {
        group: modes
        text: tray.app.tr("Walk Around")
        checkable: true
        checked: tray.app.settings.mode === "walking"
        onTriggered: tray.app.setMode("walking")
      }
      MenuItem {
        group: modes
        text: tray.app.tr("Manual Animation")
        checkable: true
        checked: tray.app.settings.mode === "manual"
        onTriggered: tray.app.setMode("manual")
      }
    }
    MenuSeparator {}
    MenuItem {
      text: tray.app.tr("Settings…")
      onTriggered: tray.app.openSettings(0)
    }
    MenuSeparator {}
    MenuItem {
      text: tray.app.tr("Quit")
      onTriggered: tray.app.quit()
    }
  }
}
