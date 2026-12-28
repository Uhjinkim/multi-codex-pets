import QtQuick
import "logic.js" as Logic

/// Steps through the frames of one animation.
Timer {
  property string animation: "idle"
  property bool paused: false
  property bool reduceMotion: false
  property int position: 0
  readonly property int row: Logic.ANIMATIONS[animation].row
  readonly property var durations: Logic.ANIMATIONS[animation].durations
  readonly property int frame: reduceMotion ? 0 : Math.min(position, durations.length - 1)

  function randomize() {
    position = Math.floor(Math.random() * durations.length);
  }

  interval: durations[frame]
  repeat: true
  running: !paused && !reduceMotion
  onTriggered: position = (frame + 1) % durations.length
  // Both running rows share timing, so turning around keeps the current frame.
  onAnimationChanged: if (!animation.startsWith("running-")) position = 0
}
