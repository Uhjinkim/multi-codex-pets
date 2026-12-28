import QtQuick
import QtQuick.Controls.Fusion
import QtQuick.Layouts

/// Right-click menu, drawn inside the overlay.
Frame {
  id: menu
  required property var app
  readonly property var pet: app.menu.pet

  background: Rectangle {
    color: menu.palette.window
    border.color: menu.palette.mid
    radius: 8
    // Keep clicks between controls from closing the menu.
    MouseArea { anchors.fill: parent; acceptedButtons: Qt.AllButtons }
  }

  component Action: ToolButton {
    Layout.fillWidth: true
  }

  ColumnLayout {
    spacing: 4

    Label {
      Layout.maximumWidth: 260
      text: menu.app.petName(menu.pet.petID)
      textFormat: Text.PlainText
      font.bold: true
      elide: Text.ElideRight
    }
    RowLayout {
      AgentIcon { visible: menu.pet.session !== null; kind: menu.pet.session?.kind ?? "Codex"; size: 18 }
      Label {
        Layout.maximumWidth: 240
        text: menu.app.sessionName(menu.pet.session)
        textFormat: Text.PlainText
        elide: Text.ElideRight
      }
    }
    Label {
      visible: menu.pet.session !== null
      text: menu.pet.session ? `${menu.pet.session.kind} · ${menu.app.tr(menu.pet.session.activity)}` : ""
      opacity: 0.7
    }
    MenuSeparator { Layout.fillWidth: true }

    Label { text: menu.app.tr("Pet Size") }
    Choice {
      Layout.fillWidth: true
      options: [{ text: menu.app.tr("Use Shared Size"), value: null },
        ...[50, 75, 100, 125, 150, 175, 200].map(size => ({ text: size + "%", value: size / 100 }))]
      value: menu.pet.saved.scale ?? null
      onChosen: value => menu.app.changePet(menu.pet.petID, { scale: value })
    }
    Label {
      visible: tracking.visible
      text: menu.app.tr("Cursor Tracking")
    }
    Choice {
      id: tracking
      Layout.fillWidth: true
      visible: menu.app.cursorAvailable && menu.pet.pet?.version === 2
      options: ["Off", "Always", "When Shaken"].map(mode => ({ text: menu.app.tr(mode), value: mode }))
      value: menu.pet.cursorMode
      onChosen: value => menu.app.changePet(menu.pet.petID, { cursor: value })
    }
    CheckBox {
      text: menu.app.tr("Lock Position")
      checked: menu.pet.locked
      onToggled: menu.app.changePet(menu.pet.petID, { locked: checked })
    }
    CheckBox {
      text: menu.app.tr("Mute This Pet")
      checked: menu.pet.saved.muted ?? false
      onToggled: menu.app.setMuted(menu.pet.petID, checked)
    }
    MenuSeparator { Layout.fillWidth: true }

    Action {
      text: menu.app.tr("Change Session…")
      onClicked: menu.app.requestSession(menu.pet.petID)
    }
    Action {
      text: menu.app.tr("Pet Settings…")
      onClicked: menu.app.openSheet("details", menu.pet.petID)
    }
    Action {
      text: menu.app.tr("Settings…")
      onClicked: menu.app.openSettings(0)
    }
    Action {
      text: menu.app.tr("Hide Pets")
      onClicked: menu.app.setHidden(true)
    }
    Action {
      text: menu.app.tr("Quit")
      onClicked: menu.app.quit()
    }
  }
}
