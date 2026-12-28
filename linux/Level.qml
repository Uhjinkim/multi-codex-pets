import QtQuick
import QtQuick.Controls.Fusion
import QtQuick.Layouts

/// A labeled slider with its value.
RowLayout {
  id: level
  property string text
  property alias from: slider.from
  property alias to: slider.to
  property alias stepSize: slider.stepSize
  property alias value: slider.value
  property var format: value => Math.round(value * 100) + "%"
  signal moved(real value)

  Layout.fillWidth: true
  Label { text: level.text; Layout.preferredWidth: 200; wrapMode: Text.Wrap }
  Slider {
    id: slider
    Layout.fillWidth: true
    Accessible.name: level.text
    onMoved: level.moved(value)
  }
  Label { text: level.format(slider.value); Layout.preferredWidth: 50 }
}
