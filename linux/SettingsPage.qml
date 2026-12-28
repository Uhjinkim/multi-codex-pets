import QtQuick
import QtQuick.Controls.Fusion
import QtQuick.Layouts

/// A scrolling column that follows the window width.
ScrollView {
  id: page
  default property alias content: column.data
  contentWidth: availableWidth
  ColumnLayout {
    id: column
    width: page.availableWidth - 12
    spacing: 10
  }
}
