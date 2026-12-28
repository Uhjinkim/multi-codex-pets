import QtQuick
import QtQuick.Controls.Fusion

/// Linux has no shared Reduce Motion setting, so the app keeps its own.
CheckBox {
  required property var app
  text: app.tr("Reduce Motion")
  checked: app.preferences.reduceMotion
  onToggled: app.change({ reduceMotion: checked })
}
