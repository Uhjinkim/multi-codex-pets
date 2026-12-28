import QtQuick
import QtQuick.Controls.Fusion

/// A combo box over [{ text, value }] that stays in sync with an external value.
ComboBox {
  id: choice
  property var options: []
  property var value
  signal chosen(var value)

  function sync() {
    if (options) currentIndex = options.findIndex(option => option.value === value);
  }

  model: options
  textRole: "text"
  onModelChanged: sync()
  onValueChanged: sync()
  Component.onCompleted: sync()
  onActivated: index => chosen(options[index].value)
}
