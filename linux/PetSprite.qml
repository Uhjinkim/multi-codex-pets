import QtQuick
import "logic.js" as Logic

/// One cell of a pet's sprite sheet.
Item {
  id: sprite
  property string sheet
  property int version: 1
  property int row: 0
  property int column: 0
  property var cells: null  // saved direction frame arrangement
  readonly property var cell: Logic.resolveCell(cells, row, column)

  clip: true
  transform: Scale { origin.x: sprite.width / 2; xScale: sprite.cell.mirrored ? -1 : 1 }

  Image {
    source: sprite.sheet
    asynchronous: true
    x: -sprite.cell.column * sprite.width
    y: -sprite.cell.row * sprite.height
    width: sprite.width * 8
    height: sprite.height * (sprite.version === 2 ? 11 : 9)
    mipmap: true
  }
}
