pragma ComponentBehavior: Bound
import QtQuick
import "logic.js" as Logic

/// Draws a PetState on one monitor and handles its pointer input.
Item {
  id: view

  required property var modelData
  required property var app
  required property var screen
  readonly property var pet: modelData
  readonly property var label: pet.saved.label ?? ({})
  readonly property bool isHere: x + width / 2 >= 0 && x + width / 2 < screen.width
    && y + height / 2 >= 0 && y + height / 2 < screen.height
  readonly property string name: app.petName(pet.petID)

  x: pet.x - screen.x
  y: pet.y - screen.y
  width: pet.width
  height: pet.height

  PetSprite {
    anchors.fill: parent
    sheet: view.pet.pet?.sheet ?? ""
    version: view.pet.pet?.version ?? 1
    row: view.pet.row
    column: view.pet.column
    cells: view.app.petCells(view.pet.petID)
  }

  component Bubble: Rectangle {
    id: bubble
    property alias text: content.text
    property alias font: content.font
    property alias textColor: content.color
    property bool above: true
    readonly property real preferred: above ? -height - 3 : view.height + 3
    readonly property real alternate: above ? view.height + 3 : -height - 3
    readonly property bool fits: view.y + preferred >= 0 && view.y + preferred + height <= view.screen.height

    x: Logic.clamp(view.x + (view.width - width) / 2, 0, view.screen.width - width) - view.x
    y: fits ? preferred : alternate
    width: content.implicitWidth + 12
    height: content.implicitHeight + 6
    radius: 6

    Text {
      id: content
      anchors.centerIn: parent
      width: Math.min(implicitWidth, 320)
      horizontalAlignment: Text.AlignHCenter
      textFormat: Text.PlainText
      elide: Text.ElideRight
      color: "white"
    }
  }

  Bubble {
    visible: view.isHere && (view.label.position ?? "Hidden") !== "Hidden"
    above: view.label.position === "Above Pet"
    text: view.name
    font.pixelSize: view.label.size ?? 12
    font.weight: Font.Medium
    textColor: view.label.color ?? "#ffffff"
    color: Qt.alpha(view.label.background ?? "#000000", view.label.opacity ?? 0.65)
  }

  Bubble {
    visible: mouse.containsMouse && !mouse.pressed && !view.app.menu
    z: 1
    above: view.label.position !== "Above Pet"
    color: "#e6202020"
    font.pixelSize: 12
    text: view.pet.session
      ? [view.name, view.app.sessionName(view.pet.session),
        `${view.pet.session.kind} · ${view.app.tr(view.pet.session.activity)}`].join("\n")
      : view.name
  }

  MouseArea {
    id: mouse
    property point start
    property point origin
    property real turnX
    property bool moved

    anchors.fill: parent
    hoverEnabled: true
    acceptedButtons: Qt.LeftButton | Qt.RightButton

    onEntered: if (view.pet.pet?.version === 1 && !view.pet.dragging) view.pet.gesture = "jumping"
    onExited: if (view.pet.gesture === "jumping") view.pet.gesture = ""

    onPressed: event => {
      const point = mapToItem(null, event.x, event.y);
      if (event.button === Qt.RightButton) {
        view.app.menu = { pet: view.pet, screen: view.screen.name, x: point.x, y: point.y };
        return;
      }
      start = point;
      origin = Qt.point(view.pet.x, view.pet.y);
      turnX = point.x;
      moved = false;
      view.pet.dragging = true;
    }
    onPositionChanged: event => {
      if (!view.pet.dragging) return;
      const point = mapToItem(null, event.x, event.y);
      if (Math.hypot(point.x - start.x, point.y - start.y) > 4) moved = true;
      if (!moved || view.pet.locked) return;
      view.pet.x = origin.x + point.x - start.x;
      view.pet.y = origin.y + point.y - start.y;
      // Follow recent movement and ignore small jitter.
      const running = view.pet.gesture;
      if (point.x - turnX > 4) view.pet.gesture = "running-right";
      else if (point.x - turnX < -4) view.pet.gesture = "running-left";
      if (view.pet.gesture !== running) turnX = point.x;
      else if (running === "running-right") turnX = Math.max(turnX, point.x);
      else if (running === "running-left") turnX = Math.min(turnX, point.x);
    }
    onReleased: event => {
      if (event.button !== Qt.LeftButton || !view.pet.dragging) return;
      endPress();
      if (!moved && containsMouse) view.pet.click();
    }
    onCanceled: if (view.pet.dragging) endPress()

    function endPress() {
      view.pet.dragging = false;
      view.pet.gesture = "";
      if (moved && !view.pet.locked) view.pet.settle(view.pet.x, view.pet.y);
    }
  }
}
