pragma ComponentBehavior: Bound
import QtQuick
import QtQuick.Controls.Fusion
import QtQuick.Layouts
import "logic.js" as Logic

ColumnLayout {
  id: page
  required property var app

  function tr(key: string, ...values): string { return app.tr(key, ...values); }
  function search() { Qt.openUrlExternally(Logic.petSearchURL(query.text)); }

  RowLayout {
    ColumnLayout {
      Heading { text: page.tr("Choose Your Pets") }
      Note {
        text: page.tr("%d selected · %d available",
          page.app.pets.filter(pet => page.app.selectedIDs.includes(pet.id)).length, page.app.pets.length)
      }
    }
    Button { text: page.tr("Select All"); onClicked: page.app.select(page.app.pets.map(pet => pet.id)) }
    Button { text: page.tr("Clear"); onClicked: page.app.select([]) }
  }
  RowLayout {
    TextField {
      id: query
      Layout.fillWidth: true
      placeholderText: page.tr("Character name or alias")
      onAccepted: page.search()
    }
    Button { text: page.tr("Find on Codex Pets…"); onClicked: page.search() }
  }
  Note { text: page.tr("Install a pet from the website, then use Refresh Pets to load it here.") }

  SettingsPage {
    id: list
    Layout.fillWidth: true
    Layout.fillHeight: true

    Note {
      visible: !page.app.pets.length
      text: page.tr("No pets found. Open the custom pet folder to add a pet, then refresh.")
    }
    Repeater {
      model: [{ title: "Codex Defaults", custom: false }, { title: "Custom Pets", custom: true }]
      ColumnLayout {
        id: group
        required property var modelData
        readonly property var pets: page.app.pets.filter(pet => pet.custom === modelData.custom)
        visible: pets.length > 0
        Heading { text: page.tr(group.modelData.title) }
        GridLayout {
          columns: 3
          uniformCellWidths: true
          Repeater {
            model: group.pets
            Frame {
              id: card
              required property var modelData
              readonly property string petID: modelData.id
              readonly property bool selected: page.app.selectedIDs.includes(petID)
              readonly property var saved: page.app.preferences.pets[petID] ?? ({})
              Layout.fillWidth: true
              background: Rectangle {
                radius: 10
                color: card.selected ? Qt.alpha(card.palette.highlight, 0.1) : card.palette.base
                border.color: card.selected ? card.palette.highlight : card.palette.mid
              }

              ColumnLayout {
                anchors.fill: parent
                RowLayout {
                  CheckBox {
                    Layout.fillWidth: true
                    text: page.app.petName(card.petID)
                    checked: card.selected
                    onToggled: page.app.toggleSelected(card.petID)
                  }
                  Label { visible: card.saved.locked ?? false; text: "🔒"; Accessible.name: page.tr("Lock Position") }
                  Label { visible: card.saved.muted ?? false; text: "🔇"; Accessible.name: page.tr("Mute This Pet") }
                  Label { visible: card.modelData.version === 2; text: "V2"; font.bold: true; opacity: 0.7 }
                }
                PetSprite {
                  Layout.alignment: Qt.AlignHCenter
                  implicitWidth: 84
                  implicitHeight: 91
                  sheet: card.modelData.sheet
                  version: card.modelData.version
                  Accessible.role: Accessible.Button
                  Accessible.name: page.tr(card.selected ? "Hide %@" : "Show %@", page.app.petName(card.petID))
                  TapHandler { onTapped: page.app.toggleSelected(card.petID) }
                }
                Note {
                  text: page.tr("Click: %d · Alerts: %d", card.modelData.sounds.filter(sound => sound.click).length,
                    card.modelData.sounds.filter(sound => sound.alert).length)
                }
                RowLayout {
                  Repeater {
                    model: [
                      { kind: "animations", title: "Animations…" }, { kind: "sounds", title: "Sounds…" },
                      { kind: "details", title: "Settings…" },
                    ]
                    Button {
                      required property var modelData
                      Layout.fillWidth: true
                      leftPadding: 3
                      rightPadding: 3
                      text: page.tr(modelData.title)
                      font.pixelSize: 12
                      onClicked: page.app.openSheet(modelData.kind, card.petID)
                    }
                  }
                }
              }
            }
          }
        }
      }
    }
  }

  RowLayout {
    Button { enabled: Boolean(page.app.petFolder); text: page.tr("Open Custom Pet Folder…"); onClicked: page.app.openFolder(page.app.petFolder) }
    Item { Layout.fillWidth: true }
    Button {
      text: page.tr("Recover Pets")
      onClicked: page.app.petStates.forEach(pet => pet.settle(pet.x, pet.y))
    }
    Button { text: page.tr("Refresh Pets"); onClicked: page.app.refreshPets() }
  }
}
