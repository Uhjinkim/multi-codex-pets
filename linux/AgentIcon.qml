import QtQuick

/// Service mark on a light tile, because some marks are plain black.
Rectangle {
  property string kind
  property int size: 24
  implicitWidth: size
  implicitHeight: size
  radius: size / 4
  color: "#f2f2f2"

  Image {
    anchors { fill: parent; margins: parent.size * 0.16 }
    source: Qt.resolvedUrl(`agents/${parent.kind.toLowerCase()}.png`)
    fillMode: Image.PreserveAspectFit
    mipmap: true
  }
}
