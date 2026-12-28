import QtQuick
import QtQuick.Controls.Fusion
import QtQuick.Layouts

/// Volume and mute shared by all pets.
ColumnLayout {
  id: volumes
  required property var app
  Layout.fillWidth: true

  CheckBox {
    text: volumes.app.tr("Mute All Pets")
    checked: volumes.app.preferences.muted
    onToggled: volumes.app.setMutedAll(checked)
  }
  Level {
    enabled: !volumes.app.preferences.muted
    text: volumes.app.tr("Click Volume")
    value: volumes.app.preferences.clickVolume
    onMoved: value => volumes.app.change({ clickVolume: value })
  }
  Level {
    enabled: !volumes.app.preferences.muted
    text: volumes.app.tr("Alert Volume")
    value: volumes.app.preferences.alertVolume
    onMoved: value => volumes.app.change({ alertVolume: value })
  }
}
