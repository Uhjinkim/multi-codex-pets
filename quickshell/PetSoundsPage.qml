pragma ComponentBehavior: Bound
import QtQuick
import QtQuick.Controls.Fusion
import QtQuick.Dialogs
import QtQuick.Layouts
import "logic.js" as Logic

SettingsPage {
  id: page
  required property var app
  required property string petID
  property string pool  // empty edits the default alert pool
  property string addingRole: "click"
  readonly property var pet: app.petsByID[petID]
  readonly property var saved: app.preferences.pets[petID] ?? ({})
  readonly property var alertNames: Logic.alertSounds(pet, pool).map(sound => sound.name)
  readonly property bool muted: app.preferences.muted || (saved.muted ?? false)
  readonly property string poolTitle: pool === Logic.ORCA_MESSAGE ? "Orca message sent" : pool || "Default alerts"

  function tr(key: string, ...values): string { return app.tr(key, ...values); }
  function search() {
    app.preview.stopPreview();
    Qt.openUrlExternally(Logic.soundSearchURL(query.text));
  }
  function add(role: string) {
    addingRole = role;
    files.open();
  }

  Component.onDestruction: app.preview.stopPreview()

  FileDialog {
    id: files
    title: page.tr(page.addingRole === "click" ? "Add Click Sounds" : "Add Notification Sounds")
    fileMode: FileDialog.OpenFiles
    nameFilters: [page.tr("Audio File") + " (*.wav *.mp3 *.m4a *.aif *.aiff *.caf *.ogg *.flac)"]
    onAccepted: page.app.edit("add-sounds", page.petID, page.addingRole, page.addingRole === "alert" ? page.pool : "",
      ...Array.from(selectedFiles).map(url => decodeURIComponent(url.toString().replace(/^file:\/\//, ""))))
  }

  Heading { text: page.tr("Sounds for %@", page.app.petName(page.petID)) }
  Note { text: page.tr("Choose multiple sounds for random playback.") }
  CheckBox {
    text: page.tr("Mute This Pet")
    checked: page.saved.muted ?? false
    onToggled: page.app.setMuted(page.petID, checked)
  }
  Level {
    enabled: !(page.saved.muted ?? false)
    text: page.tr("Pet Volume")
    value: page.saved.volume ?? 1
    onMoved: value => page.app.changePet(page.petID, { volume: value })
  }
  CheckBox {
    id: globalVolume
    text: page.tr("Global Volume — All Pets")
  }
  VolumeSettings {
    visible: globalVolume.checked
    Layout.leftMargin: 24
    app: page.app
  }
  Note {
    visible: page.app.preferences.muted
    text: page.tr("All pet sounds are muted. Unmute in Global Volume to hear this pet.")
  }

  RowLayout {
    TextField {
      id: query
      Layout.fillWidth: true
      placeholderText: page.tr("Character name or alias")
      Component.onCompleted: text = page.pet.name
      onAccepted: page.search()
    }
    Button { text: page.tr("Find on Myinstants…"); onClicked: page.search() }
  }
  Note {
    text: page.tr("Preview and download in your browser, then add the file as a click or alert sound below.")
  }

  Heading { text: page.tr("Audio Files (%d)", page.pet.sounds.length) }
  RowLayout {
    Button { text: page.tr("Add Click Sounds…"); onClicked: page.add("click") }
    Button { text: page.tr("Add Notification Sounds…"); onClicked: page.add("alert") }
    Button { text: page.tr("Open Sound Folder…"); onClicked: page.app.openFolder(page.pet.soundFolder) }
  }
  Note { text: page.tr("Selected files are copied to this pet’s sound folder. Existing files are kept.") }
  RowLayout {
    Label { text: page.tr("Alert pool"); Layout.preferredWidth: 200; wrapMode: Text.Wrap }
    Choice {
      Layout.preferredWidth: 260
      options: ["", ...Object.keys(Logic.ACTIVITY_ANIMATIONS).filter(name => name !== "Status Unknown")]
        .map(value => ({ text: page.tr(value || "Default alerts"), value }))
        .concat({ text: page.tr("Orca message sent"), value: Logic.ORCA_MESSAGE })
      value: page.pool
      onChosen: value => page.pool = value
    }
    Button {
      visible: page.pool !== ""
      enabled: page.pet.alertsByActivity[page.pool] !== undefined
      text: page.tr("Use default pool")
      onClicked: page.app.edit("default-pool", page.petID, page.pool)
    }
  }
  Note {
    text: page.pool ? page.tr("Editing alert sounds for %@.", page.tr(page.poolTitle))
      : page.tr("The default alert pool is used unless a state has its own sounds.")
  }
  RowLayout {
    Label { text: page.tr("Preview volume"); Layout.preferredWidth: 200; wrapMode: Text.Wrap }
    Choice {
      id: previewRole
      Layout.preferredWidth: 260
      property string role: "click"
      options: [{ text: page.tr("Click Volume"), value: "click" }, { text: page.tr("Alert Volume"), value: "alert" }]
      value: role
      onChosen: value => {
        page.app.preview.stopPreview();
        role = value;
      }
    }
  }
  Note {
    visible: !page.pet.sounds.length
    text: page.tr("Add audio files to enable sounds for this pet.")
  }
  Repeater {
    model: page.pet.sounds
    RowLayout {
      id: sound
      required property var modelData
      readonly property bool playing: page.app.preview.url === modelData.url
      Button {
        Layout.preferredWidth: 40
        enabled: !page.muted
        text: sound.playing ? "■" : "▶"
        Accessible.name: page.tr(sound.playing ? "Stop preview" : "Play preview")
        onClicked: page.app.preview.toggle(page.petID, sound.modelData.url, previewRole.role)
      }
      Label {
        Layout.fillWidth: true
        text: sound.modelData.name
        textFormat: Text.PlainText
        elide: Text.ElideMiddle
      }
      CheckBox {
        text: page.tr("Click")
        Accessible.name: page.tr("Click sound: %@", sound.modelData.name)
        checked: sound.modelData.click
        onToggled: page.app.edit("sound-role", page.petID, sound.modelData.name, "click", checked ? "1" : "0", "")
      }
      CheckBox {
        text: page.tr("Alert")
        Accessible.name: page.tr("Alert sound: %@", sound.modelData.name)
        checked: page.alertNames.includes(sound.modelData.name)
        onToggled: page.app.edit("sound-role", page.petID, sound.modelData.name, "alert", checked ? "1" : "0",
          page.pool)
      }
    }
  }
}
