import QtQuick
import QtQuick.Controls.Fusion
import QtQuick.Layouts
import "logic.js" as Logic

ColumnLayout {
  id: page
  required property var app
  property string kind  // empty shows every service
  property bool showsDetails: false
  property string chosenPet
  readonly property var routing: app.preferences.routing
  // Choosing a session for one pet does not change the routing until a session is picked.
  readonly property string mode: app.requestedPet ? "perPet" : routing.mode
  readonly property string petID: app.requestedPet
    || (app.shownIDs.includes(chosenPet) ? chosenPet : app.shownIDs[0] ?? "")
  readonly property string assignedID: {
    if (mode === "single") return routing.single ?? "";
    if (mode !== "perPet") return "";
    return (routing.mode === "perPet" ? routing.perPet[petID] : app.assigned[petID]?.id) ?? "";
  }
  readonly property var matching: app.sessions.filter(session => {
    const words = [app.sessionName(session), session.kind, session.agent, tr(session.activity)];
    return (completed.checked || session.activity !== "Completed")
      && words.some(word => word.toLowerCase().includes(search.text.trim().toLowerCase()));
  })
  // One flat list: service headers, activity headers and sessions.
  readonly property var rows: ["Orca", "Claude", "Codex", "Antigravity"].filter(name => !kind || kind === name)
    .reduce((rows, name) => {
      const sessions = matching.filter(session => session.kind === name);
      if (sessions.length) rows.push({ kind: name, count: sessions.length });
      for (const activity of Object.keys(Logic.ACTIVITY_ANIMATIONS)) {
        const group = sessions.filter(session => session.activity === activity);
        if (group.length) rows.push({ activity }, ...group.map(session => ({ session })));
      }
      return rows;
    }, [])

  function tr(key: string, ...values): string { return app.tr(key, ...values); }

  function time(date): string { return date ? date.toLocaleTimeString(Qt.locale(), Locale.ShortFormat) : ""; }

  function assign(id) {
    if (mode === "perPet") {
      if (!petID) return;
      app.route({ mode: "perPet", perPet: Object.assign({}, routing.perPet, { [petID]: id }) });
    } else {
      app.route({ mode: "single", single: id });
    }
    chosenPet = petID;
    app.requestedPet = "";
  }

  Connections {
    target: page.app
    function onRequestedPetChanged() { page.revealRequested(); }
  }
  Component.onCompleted: revealRequested()

  function revealRequested() {
    if (!app.requestedPet) return;
    search.text = "";
    kind = "";
    if (app.assigned[app.requestedPet]?.activity === "Completed") completed.checked = true;
  }

  RowLayout {
    ColumnLayout {
      Heading { text: page.tr("Agent Sessions") }
      Note { text: page.tr("%d conversations detected", page.app.sessions.length) }
    }
    Button { text: page.tr("Refresh Sessions"); onClicked: page.app.refreshSessions() }
  }
  RowLayout {
    Label { text: page.tr("Assignment"); Layout.preferredWidth: 120 }
    Choice {
      Layout.fillWidth: true
      options: [
        { text: page.tr("Automatic"), value: "automatic" },
        { text: page.tr("One Session"), value: "single" },
        { text: page.tr("Per Pet"), value: "perPet" },
      ]
      value: page.mode
      onChosen: value => {
        page.app.requestedPet = "";
        page.app.route({ mode: value, single: page.routing.single ?? page.app.sessions[0]?.id ?? null });
      }
    }
  }
  RowLayout {
    visible: page.mode === "perPet"
    Label { text: page.tr("Assign to"); Layout.preferredWidth: 120 }
    Choice {
      Layout.fillWidth: true
      displayText: page.petID ? page.app.petName(page.petID) : page.tr("No pets selected")
      options: page.app.shownIDs.map(id => ({ text: page.app.petName(id), value: id }))
      value: page.petID
      onChosen: value => {
        page.chosenPet = value;
        if (page.app.requestedPet) page.app.requestedPet = value;
      }
    }
    Button { text: page.tr("Automatic"); enabled: page.petID !== ""; onClicked: page.assign(null) }
    Button { text: page.tr("Idle"); enabled: page.petID !== ""; onClicked: page.assign("idle") }
  }
  RowLayout {
    Note {
      text: {
        if (page.mode === "automatic") return page.tr("Sessions are distributed automatically across agent types.");
        if (page.assignedID === "idle") return page.tr("Assigned: Idle");
        if (!page.assignedID) return page.tr("Assigned: Automatic");
        const session = page.app.sessions.find(item => item.id === page.assignedID);
        return session ? page.tr("Assigned: %@", page.app.sessionName(session))
          : page.tr("Assigned session unavailable — Idle");
      }
    }
    Button {
      visible: page.app.preferences.mode !== "sessions"
      text: page.tr("Enable Session Mode")
      onClicked: page.app.setMode("sessions")
    }
  }
  RowLayout {
    TextField {
      id: search
      Layout.fillWidth: true
      placeholderText: page.tr("Search sessions")
    }
    CheckBox {
      id: completed
      text: page.tr("Completed (%d)", page.app.sessions.filter(session => session.activity === "Completed").length)
    }
  }
  Flow {
    Layout.fillWidth: true
    spacing: 6
    Repeater {
      model: ["", "Orca", "Claude", "Codex", "Antigravity"]
      Button {
        required property string modelData
        readonly property int count: page.app.sessions.filter(session => (!modelData || session.kind === modelData)
          && (completed.checked || session.activity !== "Completed")).length
        text: `${modelData || page.tr("All")}  ${count}`
        checkable: true
        autoExclusive: true
        checked: page.kind === modelData
        onClicked: page.kind = modelData
      }
    }
  }
  Note {
    visible: page.app.detectionFailed
    text: page.tr("Session detection unavailable. Please try again.")
  }

  ListView {
    id: list
    Layout.fillWidth: true
    Layout.fillHeight: true
    clip: true
    spacing: 4
    model: page.rows
    ScrollBar.vertical: ScrollBar {}

    Note {
      anchors { left: parent.left; right: parent.right; top: parent.top; topMargin: 32 }
      visible: list.count === 0
      horizontalAlignment: Text.AlignHCenter
      text: page.tr(page.app.sessions.length
        ? "No matching sessions. Try another search or show completed sessions."
        : "No agent sessions found. Start an agent to see it here.")
    }

    delegate: Loader {
      id: row
      required property var modelData
      width: ListView.view.width - 12
      sourceComponent: modelData.kind ? service : modelData.activity ? activity : session

      Component {
        id: service
        RowLayout {
          AgentIcon { kind: row.modelData.kind; size: 28 }
          Heading { text: `${row.modelData.kind}  ${row.modelData.count}`; Layout.topMargin: 0 }
        }
      }
      Component {
        id: activity
        Note { text: page.tr(row.modelData.activity) }
      }
      Component {
        id: session
        ItemDelegate {
          id: item
          readonly property var value: row.modelData.session
          readonly property bool assigned: page.assignedID === value.id
          highlighted: assigned
          enabled: page.mode !== "perPet" || page.petID !== ""
          Accessible.name: page.tr("Assign %@", page.app.sessionName(value))
          onClicked: page.assign(value.id)
          contentItem: RowLayout {
            AgentIcon { visible: item.value.kind === "Orca"; kind: item.value.agent }
            ColumnLayout {
              spacing: 2
              Label {
                Layout.fillWidth: true
                text: page.app.sessionName(item.value)
                textFormat: Text.PlainText
                wrapMode: Text.Wrap
                maximumLineCount: 2
                elide: Text.ElideRight
                color: item.assigned ? item.palette.highlightedText : item.palette.text
              }
              Note {
                color: item.assigned ? item.palette.highlightedText : item.palette.text
                text: [
                  item.value.pid ? `${item.value.agent} · PID ${item.value.pid}`
                    : page.tr("%@ · Orca conversation", item.value.agent),
                  item.value.raw ? page.tr("Unrecognized provider state: %@", item.value.raw) : "",
                ].filter(Boolean).join("\n")
              }
            }
            Label {
              visible: item.assigned
              text: "✓"
              color: item.palette.highlightedText
              Accessible.name: page.tr("Assigned")
            }
          }
        }
      }
    }
  }

  Note {
    visible: page.app.lastMessage !== null
    text: page.app.lastMessage ? page.tr("Orca message detected: %@ · %@", page.app.lastMessage.sender,
      page.time(page.app.lastMessage.at)) : ""
  }
  RowLayout {
    Note { text: page.app.lastCheck ? page.tr("Last checked: %@", page.time(page.app.lastCheck)) : "" }
    Button {
      visible: page.app.diagnostics.length > 0 || page.app.unlinked.length > 0
      text: page.tr("Detection details")
      checkable: true
      checked: page.showsDetails
      onToggled: page.showsDetails = checked
    }
  }
  Note {
    visible: page.showsDetails && (page.app.diagnostics.length > 0 || page.app.unlinked.length > 0)
    text: [
      ...page.app.diagnostics.map(line => page.tr(line)),
      page.app.lastSuccess ? page.tr("Last successful check: %@", page.time(page.app.lastSuccess)) : "",
      ...(page.app.unlinked.length ? [
        page.tr("%d processes without a linked conversation", page.app.unlinked.length),
        page.tr("Background services and launchers are not assignable sessions."),
        page.app.unlinked.map(process => `${process.agent} · PID ${process.pid}`).join(", "),
      ] : []),
    ].filter(Boolean).join("\n")
  }
}
