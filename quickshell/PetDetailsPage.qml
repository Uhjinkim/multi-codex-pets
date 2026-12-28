pragma ComponentBehavior: Bound
import QtQuick
import QtQuick.Controls.Fusion
import QtQuick.Dialogs
import QtQuick.Layouts
import "logic.js" as Logic

SettingsPage {
  id: page
  required property var app
  required property string petID
  readonly property var pet: app.petsByID[petID]
  readonly property var saved: app.preferences.pets[petID] ?? ({})
  readonly property var label: saved.label ?? ({})
  readonly property string position: label.position ?? "Hidden"
  readonly property bool shown: app.selectedIDs.includes(petID)
  readonly property real petScale: Logic.clamp(saved.scale ?? app.preferences.scale, 0.5, 2)

  function tr(key: string, ...values): string { return app.tr(key, ...values); }
  function set(values) { app.changePet(petID, values); }
  function setLabel(values) { set({ label: Object.assign({}, label, values) }); }
  function saveName() {
    const text = name.text.trim().replace(/\s+/g, " ");
    if (text) set({ name: text });
  }

  component Named: RowLayout {
    property alias text: title.text
    Label { id: title; Layout.preferredWidth: 200; wrapMode: Text.Wrap }
  }

  component ColorButton: Named {
    id: colorRow
    property string value
    signal picked(string value)
    Button {
      id: swatch
      Accessible.name: colorRow.text
      implicitWidth: 60
      contentItem: Rectangle { color: colorRow.value; radius: 3; border.color: "gray" }
      onClicked: dialog.open()
    }
    ColorDialog {
      id: dialog
      title: colorRow.text
      selectedColor: colorRow.value
      onAccepted: colorRow.picked(selectedColor.toString().slice(0, 7))
    }
  }

  component PreviewLabel: Rectangle {
    Layout.alignment: Qt.AlignHCenter
    implicitWidth: Math.min(previewText.implicitWidth, 280) + 16
    implicitHeight: previewText.implicitHeight + 8
    radius: 6
    color: Qt.alpha(page.label.background ?? "#000000", page.label.opacity ?? 0.65)
    Text {
      id: previewText
      anchors.centerIn: parent
      width: Math.min(implicitWidth, 280)
      elide: Text.ElideRight
      textFormat: Text.PlainText
      text: page.app.petName(page.petID)
      color: page.label.color ?? "#ffffff"
      font { pixelSize: page.label.size ?? 12; weight: Font.Medium }
    }
  }

  Heading { text: page.tr("Settings for %@", page.app.petName(page.petID)) }
  RowLayout {
    TextField {
      id: name
      Layout.fillWidth: true
      Accessible.name: page.tr("Pet Name")
      placeholderText: page.tr("Pet Name")
      text: page.app.petName(page.petID)
      onAccepted: page.saveName()
    }
    Button {
      text: page.tr("Save")
      enabled: name.text.trim() !== "" && name.text !== page.app.petName(page.petID)
      onClicked: page.saveName()
    }
    Button {
      visible: Boolean(page.saved.name)
      text: page.tr("Use Original Name")
      onClicked: {
        page.set({ name: "" });
        name.text = page.app.petName(page.petID);
      }
    }
  }
  Note { text: page.tr("Only the display name changes. Files and session assignments stay the same.") }
  Named {
    text: page.tr("Pet Size")
    Choice {
      Layout.preferredWidth: 260
      options: [{ text: page.tr("Use Shared Size"), value: null },
        ...[50, 75, 100, 125, 150, 175, 200].map(size => ({ text: size + "%", value: size / 100 }))]
      value: page.saved.scale ?? null
      onChosen: value => page.set({ scale: value })
    }
  }
  Named {
    visible: page.app.cursorAvailable && page.pet.version === 2
    text: page.tr("Cursor Tracking")
    Choice {
      Layout.preferredWidth: 260
      options: ["Off", "Always", "When Shaken"].map(mode => ({ text: page.tr(mode), value: mode }))
      value: page.saved.cursor ?? page.app.preferences.cursor
      onChosen: value => page.set({ cursor: value })
    }
  }
  CheckBox {
    text: page.tr("Lock Position")
    checked: page.saved.locked ?? false
    onToggled: page.set({ locked: checked })
  }
  CheckBox {
    text: page.tr("Mute This Pet")
    checked: page.saved.muted ?? false
    onToggled: page.app.setMuted(page.petID, checked)
  }
  Named {
    visible: page.app.areas.length > 1
    enabled: page.shown && !page.app.petsHidden
    text: page.tr("Move to Display")
    Repeater {
      model: page.app.areas
      Button {
        required property var modelData
        text: modelData.name
        onClicked: page.app.petStates.find(pet => pet.petID === page.petID).moveToArea(modelData)
      }
    }
  }
  RowLayout {
    Button {
      text: page.tr("Change Session…")
      enabled: page.shown
      onClicked: page.app.requestSession(page.petID)
    }
    Button {
      visible: Boolean(page.app.assigned[page.petID])
      text: page.tr("Open Agent App")
      onClicked: page.app.openAgentApp(page.app.assigned[page.petID])
    }
  }

  Heading { text: page.tr("Name Label") }
  ColumnLayout {
    Layout.alignment: Qt.AlignHCenter
    Layout.minimumHeight: 120
    spacing: 3
    PreviewLabel { visible: page.position === "Above Pet" }
    PetSprite {
      Layout.alignment: Qt.AlignHCenter
      implicitWidth: 80 * page.petScale
      implicitHeight: implicitWidth * Logic.CELL_HEIGHT / Logic.CELL_WIDTH
      sheet: page.pet.sheet
      version: page.pet.version
    }
    PreviewLabel { visible: page.position === "Below Pet" }
  }
  Named {
    text: page.tr("Label Position")
    Choice {
      Layout.preferredWidth: 260
      options: ["Hidden", "Above Pet", "Below Pet"].map(value => ({ text: page.tr(value), value }))
      value: page.position
      onChosen: value => page.setLabel({ position: value })
    }
  }
  Level {
    text: page.tr("Font Size")
    from: 9; to: 28; stepSize: 1
    format: value => page.tr("%d pt", Math.round(value))
    value: page.label.size ?? 12
    onMoved: value => page.setLabel({ size: Math.round(value) })
  }
  ColorButton {
    text: page.tr("Text Color")
    value: page.label.color ?? "#ffffff"
    onPicked: value => page.setLabel({ color: value })
  }
  ColorButton {
    text: page.tr("Background Color")
    value: page.label.background ?? "#000000"
    onPicked: value => page.setLabel({ background: value })
  }
  Level {
    text: page.tr("Background Transparency")
    stepSize: 0.01
    value: 1 - (page.label.opacity ?? 0.65)
    onMoved: value => page.setLabel({ opacity: 1 - value })
  }
  Note { text: page.tr("0% is opaque; 100% is fully transparent.") }
}
