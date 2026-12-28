pragma ComponentBehavior: Bound
import QtQuick
import QtQuick.Controls.Fusion
import QtQuick.Layouts
import Quickshell
import "logic.js" as Logic

FloatingWindow {
  id: window
  required property var app
  readonly property var size: Logic.settingsLayout(screen?.width ?? 1440, screen?.height ?? 900)
  property bool placed: false

  title: app.tr("Multi Codex Pets Settings")
  color: pane.palette.window
  implicitWidth: size.width
  implicitHeight: size.height
  // Hyprland floats a window that opens with a fixed size; afterwards it may be resized.
  minimumSize: placed ? Qt.size(size.minimumWidth, size.minimumHeight) : Qt.size(size.width, size.height)
  maximumSize: placed ? Qt.size(16777215, 16777215) : Qt.size(size.width, size.height)
  onClosed: Qt.callLater(() => app.settingsOpen = false)

  Timer {
    interval: 1000
    running: true
    onTriggered: window.placed = true
  }

  Pane {
    id: pane
    anchors.fill: parent
    font.pixelSize: Math.round(14 * window.size.scale)

    ColumnLayout {
      anchors.fill: parent

      Label {
        Layout.fillWidth: true
        visible: text !== ""
        text: [window.app.settingsError, window.app.loadError, window.app.notice].filter(Boolean).join("\n")
        textFormat: Text.PlainText
        wrapMode: Text.Wrap
        color: "#d04040"
      }

      TabBar {
        Layout.fillWidth: true
        visible: !window.app.sheet
        currentIndex: window.app.settingsTab
        onCurrentIndexChanged: window.app.settingsTab = currentIndex
        Repeater {
          model: ["Pets", "Behavior", "Sessions"]
          TabButton {
            required property string modelData
            text: window.app.tr(modelData)
          }
        }
      }

      StackLayout {
        Layout.fillWidth: true
        Layout.fillHeight: true
        visible: !window.app.sheet
        currentIndex: window.app.settingsTab
        PetsPage { app: window.app }
        BehaviorPage { app: window.app }
        SessionsPage { app: window.app }
      }

      Loader {
        Layout.fillWidth: true
        Layout.fillHeight: true
        visible: active
        active: window.app.sheet !== null && window.app.petsByID[window.app.sheet.petID] !== undefined
        sourceComponent: ({
          details: detailsSheet, sounds: soundsSheet, animations: animationsSheet, directions: directionsSheet,
        })[window.app.sheet?.kind] ?? null
      }
      Component { id: detailsSheet; PetDetailsPage { app: window.app; petID: window.app.sheet.petID } }
      Component { id: soundsSheet; PetSoundsPage { app: window.app; petID: window.app.sheet.petID } }
      Component { id: animationsSheet; PetAnimationsPage { app: window.app; petID: window.app.sheet.petID } }
      Component { id: directionsSheet; PetDirectionsPage { app: window.app; petID: window.app.sheet.petID } }

      RowLayout {
        Note { text: window.app.tr("Changes apply immediately.") }
        Button {
          text: window.app.tr("Done")
          onClicked: {
            if (window.app.sheet?.kind === "directions") window.app.openSheet("animations", window.app.sheet.petID);
            else if (window.app.sheet) window.app.sheet = null;
            else window.app.settingsOpen = false;
          }
        }
      }
    }
  }
}
