import QtQuick
import Quickshell
import Quickshell.Hyprland

// Loaded only for a Hyprland display with a live IPC socket.
Scope {
  function reserved(screen) {
    return Hyprland.monitorFor(screen)?.lastIpcObject.reserved ?? [0, 0, 0, 0];
  }

  Component.onCompleted: Hyprland.refreshMonitors()
  Connections {
    target: Hyprland
    function onRawEvent(event) {
      if (["openlayer", "closelayer", "monitoradded", "configreloaded"].includes(event.name))
        Hyprland.refreshMonitors();
    }
  }
}
