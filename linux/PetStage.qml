pragma ComponentBehavior: Bound
import QtQuick
import "logic.js" as Logic

Item {
  id: stage
  required property var app
  required property var area
  readonly property bool showsMenu: app.menu?.screen === area.name

  Repeater {
    model: stage.app.petStates
    PetView {
      app: stage.app
      screen: stage.area
    }
  }

  MouseArea {
    anchors.fill: parent
    visible: stage.showsMenu
    acceptedButtons: Qt.AllButtons
    onPressed: stage.app.menu = null
  }

  Loader {
    active: stage.showsMenu
    sourceComponent: PetMenu {
      app: stage.app
      x: Logic.clamp(stage.app.menu?.x ?? 0, 0, stage.width - width)
      y: Logic.clamp(stage.app.menu?.y ?? 0, 0, stage.height - height)
    }
  }
}
