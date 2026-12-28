pragma ComponentBehavior: Bound
import QtQuick
import QtQuick.Controls.Fusion
import QtQuick.Layouts
import "logic.js" as Logic

/// Previews animations without changing the desktop pet.
SettingsPage {
  id: page
  required property var app
  required property string petID
  property string animation: "idle"
  readonly property var pet: app.petsByID[petID]
  readonly property Flickable viewport: contentItem as Flickable
  readonly property var look: {
    if (!viewport || !gaze.checked || !pointer.hovered || app.preferences.reduceMotion) return null;
    const point = pointer.point.position;
    const center = sprite.mapToItem(viewport.contentItem, sprite.width / 2, sprite.height / 2);
    const origin = viewport.mapToItem(pointer.parent, 0, 0);
    return Logic.lookFrame(point.x - origin.x + viewport.contentX - center.x,
      point.y - origin.y + viewport.contentY - center.y, 4);
  }

  function tr(key: string, ...values): string { return app.tr(key, ...values); }

  SpriteAnimator {
    id: animator
    animation: gaze.checked ? "idle" : page.animation
    paused: page.look !== null
    reduceMotion: page.app.preferences.reduceMotion
  }

  Heading { text: page.tr("Animations for %@", page.app.petName(page.petID)) }
  Note { text: page.tr("Select an animation to preview. Your desktop pet stays unchanged.") }
  CheckBox {
    id: gaze
    objectName: "previewGaze"
    visible: page.pet.version === 2
    text: page.tr("Preview Cursor Tracking")
  }
  ReduceMotion { app: page.app }
  Item {
    Layout.fillWidth: true
    implicitHeight: 260
    // Keep tracking when the pointer crosses the short preview strip onto a control.
    HoverHandler {
      id: pointer
      parent: page.Window.contentItem
      enabled: gaze.checked && page.visible && !page.app.preferences.reduceMotion
      blocking: false
    }
    PetSprite {
      id: sprite
      objectName: "previewSprite"
      anchors.centerIn: parent
      width: 144
      height: 156
      sheet: page.pet.sheet
      version: page.pet.version
      cells: page.app.petCells(page.petID)
      row: page.look?.row ?? animator.row
      column: page.look?.column ?? animator.frame
    }
  }
  Note {
    visible: gaze.checked
    text: page.tr("Move the cursor around the preview to see all 16 look directions. Reduce Motion takes priority.")
  }
  Button {
    visible: page.pet.custom
    text: page.tr("Arrange Direction Frames…")
    onClicked: page.app.openSheet("directions", page.petID)
  }
  GridLayout {
    columns: 3
    uniformCellWidths: true
    Repeater {
      model: Object.keys(Logic.ANIMATIONS)
      Button {
        required property string modelData
        Layout.fillWidth: true
        text: page.tr(Logic.ANIMATIONS[modelData].name)
        highlighted: !gaze.checked && page.animation === modelData
        onClicked: {
          gaze.checked = false;
          page.animation = modelData;
        }
      }
    }
  }
  Note { text: page.tr("Set session animations in Behavior.") }
}
