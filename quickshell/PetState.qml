import QtQuick
import Quickshell
import "logic.js" as Logic

/// One pet's position and animation, shared by the overlays of every monitor.
Scope {
  id: state

  required property var modelData
  required property var app

  readonly property string petID: modelData
  readonly property var pet: app.petsByID[petID] ?? null
  readonly property var saved: app.preferences.pets[petID] ?? ({})
  readonly property var session: app.assigned[petID] ?? null
  readonly property bool locked: saved.locked ?? false
  readonly property bool walking: app.preferences.mode === "walking" && !locked
  readonly property real width: 80 * Logic.clamp(saved.scale ?? app.preferences.scale, 0.5, 2)
  readonly property real height: width * Logic.CELL_HEIGHT / Logic.CELL_WIDTH
  property real x
  property real y

  property bool dragging: false
  property string gesture  // hover or drag animation
  property string walkAnimation: "running-right"
  property var walkTarget: null
  readonly property string baseAnimation: {
    if (app.preferences.mode === "walking") return walking ? walkAnimation : "idle";
    if (app.preferences.mode === "manual") return app.preferences.animation;
    return session
      ? app.preferences.sessionAnimations[session.activity] ?? Logic.ACTIVITY_ANIMATIONS[session.activity] : "idle";
  }
  readonly property string animation: gesture || baseAnimation

  readonly property string cursorMode: saved.cursor ?? app.preferences.cursor
  readonly property bool tracksCursor: app.cursorAvailable && pet?.version === 2 && cursorMode !== "Off" && !dragging && !gesture
    && !app.preferences.reduceMotion && ["idle", "waiting", "waving"].includes(baseAnimation)
  property var shaken: Logic.createShakeTracker()
  property int lookDirection: -1

  readonly property int row: lookDirection < 0 ? animator.row : 9 + Math.floor(lookDirection / 8)
  readonly property int column: lookDirection < 0 ? animator.frame : lookDirection % 8

  onWalkingChanged: if (walking) animator.randomize()  // pets should not march in step
  onTracksCursorChanged: resetGaze()
  function resetGaze() {
    lookDirection = -1;
    shaken = Logic.createShakeTracker();
  }
  onWidthChanged: moveTo(x, y)

  readonly property var savedX: app.windowed ? saved.windowX : saved.x
  readonly property var savedY: app.windowed ? saved.windowY : saved.y
  function position() {
    return app.windowed ? { windowX: x, windowY: y } : { x, y };
  }

  Component.onCompleted: restorePosition()
  function restorePosition() {
    if (savedX !== undefined && savedY !== undefined) return moveTo(savedX, savedY);
    const index = app.shownIDs.indexOf(petID);
    const area = app.areas[0];
    if (area) moveTo(area.x + area.width - width - 80 - index * (width + 22),
      area.y + area.height - height - 96 - index % 2 * 32);
  }

  Connections {
    target: state.app
    function onAreasChanged() {
      // Return to the saved place when its monitor comes back.
      if (state.dragging) return;
      if (state.walking && state.walkTarget) {
        state.walkTarget = null;
        state.moveTo(state.x, state.y);
      } else state.restorePosition();
    }
  }

  function moveTo(newX: real, newY: real) {
    if (!app.areas.length) return;  // all monitors are off
    const area = Logic.areaAt(app.areas, newX + width / 2, newY + height / 2);
    const point = Logic.fit({ x: newX, y: newY, width, height }, area);
    x = point.x;
    y = point.y;
  }

  function settle(newX: real, newY: real) {
    moveTo(newX, newY);
    walkTarget = null;
    app.changePet(petID, position());
  }

  function moveToArea(area) {
    settle(area.x + (area.width - width) / 2, area.y + area.height - height - 80);
  }

  function click() {
    const urls = pet.sounds.filter(sound => sound.click).map(sound => sound.url);
    if (app.petVolume(petID)) clickPlayer.playAny(urls);
  }

  function lookAt(pointerX: real, pointerY: real) {
    if (!tracksCursor) return;
    const looks = cursorMode === "Always" || shaken(pointerX, pointerY, Date.now() / 1000);
    const look = looks
      ? Logic.lookFrame(pointerX - x - width / 2, pointerY - y - height / 2, Math.min(width, height) / 4) : null;
    lookDirection = look ? (look.row - 9) * 8 + look.column : -1;
  }

  function walk(elapsed: real, now: real) {
    if (!walking || dragging || !app.areas.length) return;
    const area = Logic.areaAt(app.areas, x + width / 2, y + height / 2);
    if (!walkTarget || now >= walkTarget.until || Math.hypot(walkTarget.x - x, walkTarget.y - y) < 32)
      walkTarget = Logic.randomWalk({ width, height }, area, now);
    const dx = walkTarget.x - x;
    const dy = walkTarget.y - y;
    const step = walkTarget.speed * elapsed / Math.max(1, Math.hypot(dx, dy));
    walkAnimation = dx < 0 ? "running-left" : "running-right";
    moveTo(x + dx * step, y + dy * step);
  }

  SpriteAnimator {
    id: animator
    animation: state.animation
    paused: state.lookDirection >= 0
    reduceMotion: state.app.preferences.reduceMotion
  }

  SoundPlayer {
    id: clickPlayer
    volume: state.app.petVolume(state.petID) * state.app.preferences.clickVolume
  }
}
