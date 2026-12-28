pragma ComponentBehavior: Bound
import QtQuick
import QtQuick.Controls.Fusion
import QtQuick.Layouts
import Quickshell.Io
import "logic.js" as Logic

/// Swaps and flips running and gaze frames. The sprite file is never changed.
SettingsPage {
  id: page
  required property var app
  required property string petID
  property var cells: Logic.originalCells()
  property int selected: -1
  property string sheetHash  // sheet these edits belong to
  property string error
  readonly property var pet: app.petsByID[petID]
  readonly property string original: JSON.stringify(Logic.originalCells())
  readonly property string applied: JSON.stringify(app.petCells(petID) ?? Logic.originalCells())
  readonly property string draft: JSON.stringify(cells)

  function tr(key: string, ...values): string { return app.tr(key, ...values); }

  function pick(index: int) {
    if (selected >= 0 && selected !== index && (selected < 16) === (index < 16)) {
      cells = Logic.swapCells(cells, selected, index);
      selected = -1;
    } else {
      selected = selected === index ? -1 : index;
    }
  }

  Component.onCompleted: {
    cells = app.petCells(petID) ?? Logic.originalCells();
    sheetHash = pet.hash;
  }

  // Apply only if the sheet on disk is still the one shown here.
  Process {
    id: check
    command: ["python3", page.app.backendPath, "hash", page.pet.file]
    stdout: StdioCollector {
      onStreamFinished: {
        if (text.trim() !== page.sheetHash) {
          page.error = page.tr("The sprite file changed. Close this window, refresh pets, and try again.");
          return;
        }
        page.error = "";
        page.app.changePet(page.petID,
          { direction: page.draft === page.original ? null : { hash: page.sheetHash, cells: page.cells } });
      }
    }
  }

  Heading { text: page.tr("Arrange frames for %@", page.app.petName(page.petID)) }
  Note { text: page.tr("Select two frames to swap them. Select a frame to flip it horizontally.") }
  RowLayout {
    Button {
      text: page.tr("Swap Running Rows")
      onClicked: {
        page.cells = [...page.cells.slice(8, 16), ...page.cells.slice(0, 8), ...page.cells.slice(16)];
        page.selected = -1;
      }
    }
    Button {
      text: page.tr("Flip Selected Frame")
      enabled: page.selected >= 0
      onClicked: page.cells = Logic.flipCell(page.cells, page.selected)
    }
  }
  Repeater {
    model: ["Run Right", "Run Left", "Up to Lower Right", "Down to Upper Left"].slice(0, page.pet.version * 2)
    ColumnLayout {
      id: group
      required property string modelData
      required property int index
      Heading { text: page.tr(group.modelData) }
      RowLayout {
        spacing: 5
        Repeater {
          model: 8
          Button {
            id: frame
            required property int index
            readonly property int slot: group.index * 8 + index
            readonly property var cell: page.cells[slot]
            readonly property string position: slot < 16 ? String(index + 1) : (slot - 16) * 22.5 + "°"
            Layout.fillWidth: true
            Layout.minimumWidth: 52
            implicitHeight: 82
            highlighted: page.selected === slot
            Accessible.name: `${page.tr(group.modelData)}, ${position}`
            onClicked: page.pick(slot)
            contentItem: Column {
              PetSprite {
                anchors.horizontalCenter: parent.horizontalCenter
                width: 48
                height: 52
                sheet: page.pet.sheet
                version: page.pet.version
                row: Logic.directionFrame(frame.slot).row
                column: frame.index
                cells: page.cells
              }
              Label { anchors.horizontalCenter: parent.horizontalCenter; text: frame.position }
            }
          }
        }
      }
    }
  }
  Label {
    visible: page.error !== ""
    Layout.fillWidth: true
    text: page.error
    wrapMode: Text.Wrap
    color: "#d04040"
  }
  RowLayout {
    Button {
      text: page.tr("Restore Original Layout")
      enabled: page.draft !== page.original
      onClicked: {
        page.cells = Logic.originalCells();
        page.selected = -1;
      }
    }
    Item { Layout.fillWidth: true }
    Button {
      text: page.tr("Cancel")
      onClicked: page.app.openSheet("animations", page.petID)
    }
    Button {
      text: page.tr("Apply")
      enabled: page.draft !== page.applied
      onClicked: check.running = true
    }
  }
}
