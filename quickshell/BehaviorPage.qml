pragma ComponentBehavior: Bound
import QtQuick
import QtQuick.Controls.Fusion
import QtQuick.Layouts
import "logic.js" as Logic

SettingsPage {
  id: page
  required property var app
  readonly property var settings: app.preferences
  readonly property var animations: Object.entries(Logic.ANIMATIONS)
    .map(([value, animation]) => ({ text: tr(animation.name), value }))

  function tr(key: string, ...values): string { return app.tr(key, ...values); }

  component Field: RowLayout {
    id: row
    property string text
    property alias options: choice.options
    property alias value: choice.value
    signal chosen(var value)
    Label { text: row.text; Layout.preferredWidth: 200; wrapMode: Text.Wrap }
    Choice {
      id: choice
      Layout.preferredWidth: 260
      Accessible.name: row.text
      onChosen: value => row.chosen(value)
    }
  }

  Heading { text: page.tr("Animation Behavior") }
  Field {
    text: page.tr("Mode")
    options: [
      { text: page.tr("Follow Agent Sessions"), value: "sessions" },
      { text: page.tr("Walk Around"), value: "walking" },
      { text: page.tr("Manual Animation"), value: "manual" },
    ]
    value: page.settings.mode
    onChosen: value => page.app.setMode(value)
  }
  Field {
    enabled: page.settings.mode === "manual"
    text: page.tr("Animation")
    options: page.animations
    value: page.settings.animation
    onChosen: value => page.app.change({ animation: value })
  }
  Note { text: page.tr("Choose Manual Animation to play a fixed animation. Session assignments are in Sessions.") }

  Heading { text: page.tr("Global Volume — All Pets") }
  VolumeSettings { app: page.app }

  Heading { text: page.tr("Session Animations") }
  Note { text: page.tr("Choose the animation each session state plays for all pets.") }
  Repeater {
    model: Object.keys(Logic.ACTIVITY_ANIMATIONS)
    Field {
      required property string modelData
      readonly property string original: Logic.ACTIVITY_ANIMATIONS[modelData]
      text: page.tr(modelData)
      options: page.animations
      value: page.settings.sessionAnimations[modelData] ?? original
      onChosen: value => {
        const overrides = Object.assign({}, page.settings.sessionAnimations, { [modelData]: value });
        if (value === original) delete overrides[modelData];
        page.app.change({ sessionAnimations: overrides });
      }
    }
  }
  Button {
    text: page.tr("Restore Default Animations")
    enabled: Object.keys(page.settings.sessionAnimations).length > 0
    onClicked: page.app.change({ sessionAnimations: {} })
  }

  Heading { text: page.tr("Pet Appearance") }
  Field {
    visible: page.app.cursorAvailable
    text: page.tr("Default cursor tracking for V2 pets")
    options: ["Off", "Always", "When Shaken"].map(mode => ({ text: page.tr(mode), value: mode }))
    value: page.settings.cursor
    onChosen: value => page.app.change({ cursor: value })
  }
  Note { text: page.tr("Applies to pets without a cursor tracking override. Change each V2 pet in its options menu.") }
  Note {
    text: page.tr("Looks while idle, waiting for input, or completed. Generating, review, failure, dragging, and Reduce Motion take priority.")
  }
  Note {
    visible: !page.app.globalCursor
    text: page.app.windowed ? page.tr("Cursor tracking is limited to the pet window.")
      : page.tr("Global cursor tracking is unavailable on this desktop.")
  }
  ReduceMotion { app: page.app }
  CheckBox {
    visible: !page.app.windowed
    text: page.tr("Pass clicks through pets")
    checked: page.settings.clickThrough
    onToggled: page.app.change({ clickThrough: checked })
  }
  Note {
    visible: !page.app.windowed && page.settings.clickThrough
    text: page.tr("Use Settings or the tray to enable pet interaction again.")
  }
  Level {
    text: page.tr("Shared Pet Size")
    from: 0.5; to: 2; stepSize: 0.05
    value: page.settings.scale
    onMoved: value => page.app.change({ scale: value })
  }
  RowLayout {
    Repeater {
      model: [0.75, 1, 1.25, 1.5]
      Button {
        required property real modelData
        text: modelData * 100 + "%"
        highlighted: Math.abs(page.settings.scale - modelData) < 0.01
        onClicked: page.app.change({ scale: modelData })
      }
    }
  }

  Heading { text: page.tr("Session Alerts") }
  CheckBox {
    text: page.tr("Session sound notifications")
    checked: page.settings.alerts
    onToggled: page.app.change({ alerts: checked })
  }
  Note { text: page.tr("Assigned visible pets notify in session and walking modes. Choose alert sounds in Pets.") }
  ColumnLayout {
    visible: page.settings.alerts
    Label { text: page.tr("Notify for") }
    GridLayout {
      columns: 3
      Repeater {
        model: Object.keys(Logic.ACTIVITY_ANIMATIONS).filter(name => name !== "Status Unknown")
        CheckBox {
          required property string modelData
          text: page.tr(modelData)
          checked: page.settings.notify.includes(modelData)
          onToggled: {
            const others = page.settings.notify.filter(name => name !== modelData);
            page.app.change({ notify: checked ? [...others, modelData] : others });
          }
        }
      }
    }
    Level {
      text: page.tr("Repeat quiet time: %d sec", page.settings.cooldown)
      from: 0; to: 60; stepSize: 1
      format: value => ""
      value: page.settings.cooldown
      onMoved: value => page.app.change({ cooldown: Math.round(value) })
    }
    CheckBox {
      text: page.tr("Orca message sent")
      checked: page.settings.orcaMessages
      onToggled: page.app.change({ orcaMessages: checked })
    }
    Note {
      text: page.tr("Notify the sender’s pet for new Orca messages, separately from completion. Choose its sounds in Pets → Sounds → Alert pool.")
    }
  }
}
