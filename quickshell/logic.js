.pragma library
// Behavior shared with the Swift models: AnimationTimeline, PetSpriteVersion.lookFrame,
// CursorShakeTracker, SessionRouting, SessionStateChangeTracker, SessionNotificationPolicy,
// PetDirectionLayout, CatalogSearch and SettingsWindowLayout.

const CELL_WIDTH = 192;
const CELL_HEIGHT = 208;

const ANIMATIONS = {
  "idle": { name: "Idle", row: 0, durations: [280, 110, 110, 140, 140, 320] },
  "running-right": { name: "Running Right", row: 1, durations: repeated(8, 120, 220) },
  "running-left": { name: "Running Left", row: 2, durations: repeated(8, 120, 220) },
  "waving": { name: "Waving", row: 3, durations: repeated(4, 140, 280) },
  "jumping": { name: "Jumping", row: 4, durations: repeated(5, 140, 280) },
  "failed": { name: "Failed", row: 5, durations: repeated(8, 140, 240) },
  "waiting": { name: "Waiting", row: 6, durations: repeated(6, 150, 260) },
  "running": { name: "Running", row: 7, durations: repeated(6, 120, 220) },
  "review": { name: "Review", row: 8, durations: repeated(6, 150, 280) },
};

const ACTIVITY_ANIMATIONS = {
  "Generating": "running",
  "Monitoring Background Tasks": "review",
  "Interrupted": "waiting",
  "Status Unverified": "idle",
  "Awaiting Approval": "review",
  "Waiting for Input": "waiting",
  "Completed": "waving",
  "Failed": "failed",
  "Status Unknown": "idle",
};

const KINDS = ["Codex", "Claude", "Orca", "Antigravity"];

const DEFAULTS = {
  selected: null,
  mode: "sessions",
  animation: "idle",
  scale: 1,
  cursor: "Always",
  reduceMotion: false,
  routing: { mode: "automatic", single: null, perPet: {} },
  sessionAnimations: {},
  alerts: true,
  orcaMessages: true,
  notify: ["Completed", "Awaiting Approval", "Failed"],
  cooldown: 5,
  clickVolume: 1,
  alertVolume: 1,
  muted: false,
  pets: {},
};

// Strings that the macOS app does not have.
const KOREAN = {
  "Reduce Motion": "동작 줄이기",
  "The app for this session was not found.": "이 세션의 앱을 찾을 수 없습니다.",
  "The settings file is damaged, so changes will not be saved: %@":
    "설정 파일이 손상되어 변경 사항을 저장하지 않습니다: %@",
  "The pet helper stopped. Check that python3 is installed.":
    "펫 도우미가 중단되었습니다. python3가 설치되어 있는지 확인하세요.",
};

function repeated(count, duration, last) {
  return Array.from({ length: count }, (_, i) => i === count - 1 ? last : duration);
}

function clamp(value, low, high) {
  return Math.max(low, Math.min(high, value));
}

/// Apple .strings: "key" = "value";
function parseStrings(source) {
  const table = {};
  const pattern = /^"((?:[^"\\]|\\.)*)" = "((?:[^"\\]|\\.)*)";/gm;
  let match;  // Qt's JavaScript engine has no matchAll
  while ((match = pattern.exec(source)))
    table[JSON.parse(`"${match[1]}"`)] = JSON.parse(`"${match[2]}"`);
  return table;
}

/// Throws when the file exists but is not a settings object, so it is never overwritten.
function parseSettings(source) {
  const saved = source.trim() ? JSON.parse(source) : {};
  if (saved === null || typeof saved !== "object" || Array.isArray(saved)) throw new Error("not an object");
  const settings = Object.assign({}, DEFAULTS, saved);
  settings.routing = Object.assign({}, DEFAULTS.routing, saved.routing);
  return settings;
}

/// Screen coordinates: Y points down, and direction zero is 12 o'clock.
function lookFrame(dx, dy, deadzone) {
  if (!(Math.hypot(dx, dy) > deadzone)) return null;
  const direction = (Math.round(Math.atan2(dx, -dy) / (Math.PI / 8)) + 16) % 16;
  return { row: 9 + Math.floor(direction / 8), column: direction % 8 };
}

/// Three quick reversals make the pet look for two seconds. Times are in seconds.
function createShakeTracker() {
  let reference, direction, reversals, lastUpdate, lookUntil;
  function reset() {
    reference = lastUpdate = null;
    direction = { x: 0, y: 0 };
    reversals = [];
    lookUntil = -Infinity;
  }
  reset();
  return function update(x, y, now) {
    if (lastUpdate !== null && (now < lastUpdate || now - lastUpdate > 0.25)) reset();
    lastUpdate = now;
    if (!reference) {
      reference = { x, y };
      return false;
    }
    const delta = { x: x - reference.x, y: y - reference.y };
    const distance = Math.hypot(delta.x, delta.y);
    if (distance > 400) {
      reset();
      reference = { x, y };
      lastUpdate = now;
      return false;
    }
    if (distance >= 24) {
      if (delta.x * direction.x + delta.y * direction.y < 0) {
        reversals = reversals.filter(time => now - time <= 0.6);
        reversals.push(now);
        if (reversals.length >= 3) {
          lookUntil = now + 2;
          reversals = [];
        }
      }
      direction = delta;
      reference = { x, y };
    }
    return now < lookUntil;
  };
}

/// Maps each pet ID to its session, or null.
function assignSessions(routing, petIDs, sessions) {
  const kinds = KINDS.filter(kind => sessions.some(s => s.kind === kind));
  const byID = id => sessions.find(s => s.id === id) ?? null;
  const assigned = {};
  petIDs.forEach((petID, index) => {
    const saved = routing.perPet[petID];
    if (routing.mode === "single") assigned[petID] = byID(routing.single);
    else if (routing.mode === "perPet" && saved) assigned[petID] = byID(saved);
    else assigned[petID] = kinds.length ? sessions.find(s => s.kind === kinds[index % kinds.length]) : null;
  });
  return assigned;
}

const ORCA_MESSAGE = "orca-message-sent";

/// Decides which pets play an alert. First sight, reassignment and unknown states stay silent.
function createNotifier() {
  let previous = {};
  let previousIDs = {};
  let lastPlayed = {};

  function allowed(petID, key, cooldown, now) {
    const slot = petID + "\n" + key;
    if (now - (lastPlayed[slot] ?? -Infinity) < cooldown) return false;
    lastPlayed[slot] = now;
    return true;
  }

  return {
    reset() {
      previous = {};
      previousIDs = {};
      lastPlayed = {};
    },
    /// Pets whose session moved to one of the `notify` activities.
    changed(assigned, notify, cooldown, now) {
      const next = {};
      const result = [];
      for (const [petID, session] of Object.entries(assigned)) {
        if (!session) continue;
        const old = previous[petID];
        const known = session.activity !== "Status Unknown";
        const same = old && old.id === session.id;
        next[petID] = { id: session.id, activity: same && !known ? old.activity : session.activity };
        if (same && known && old.activity !== "Status Unknown" && old.activity !== session.activity
          && notify.includes(session.activity) && allowed(petID, session.activity, cooldown, now))
          result.push(petID);
      }
      previous = next;
      return result;
    },
    /// Pets that were already assigned to a session that sent an Orca message.
    messages(assigned, senders, cooldown, now) {
      const old = previousIDs;
      previousIDs = {};
      const result = [];
      for (const [petID, session] of Object.entries(assigned)) {
        if (!session) continue;
        previousIDs[petID] = session.id;
        if (senders.includes(session.id) && old[petID] === session.id
          && allowed(petID, ORCA_MESSAGE, cooldown, now)) result.push(petID);
      }
      return result;
    },
  };
}

/// Alert sounds for an activity or ORCA_MESSAGE; an empty key means the default pool.
function alertSounds(pet, key) {
  const names = pet.alertsByActivity[key];
  return pet.sounds.filter(sound => names ? names.includes(sound.name) : sound.alert);
}

function shuffled(values) {
  return values.map(value => [Math.random(), value]).sort((a, b) => a[0] - b[0]).map(pair => pair[1]);
}

// Direction frames: two running rows followed by the two V2 gaze rows.
const DIRECTION_ROWS = [1, 2, 9, 10];

function originalCells() {
  return Array.from({ length: 32 }, (_, source) => ({ source, mirrored: false }));
}

function directionFrame(index) {
  return { row: DIRECTION_ROWS[Math.floor(index / 8)], column: index % 8 };
}

/// Applies a saved frame arrangement to a sheet cell. `cells` may be null.
function resolveCell(cells, row, column) {
  const group = DIRECTION_ROWS.indexOf(row);
  if (!cells || group < 0) return { row, column, mirrored: false };
  const cell = cells[group * 8 + column];
  return Object.assign(directionFrame(cell.source), { mirrored: cell.mirrored });
}

/// Running and gaze frames are never mixed.
function swapCells(cells, first, second) {
  const result = cells.slice();
  if ((first < 16) === (second < 16)) [result[first], result[second]] = [cells[second], cells[first]];
  return result;
}

function flipCell(cells, index) {
  return cells.map((cell, i) => i === index ? { source: cell.source, mirrored: !cell.mirrored } : cell);
}

function validCells(cells) {
  return Array.isArray(cells) && cells.length === 32 && new Set(cells.map(cell => cell.source)).size === 32
    && cells.every((cell, i) => Number.isInteger(cell.source) && cell.source >= 0 && cell.source < 32
      && (i < 16) === (cell.source < 16));
}

function soundSearchURL(query) {
  return "https://www.myinstants.com/ko/search/?name=" + encodeURIComponent(query.trim());
}

function petSearchURL(query) {
  return "https://codex-pets.net/#/?q=" + encodeURIComponent(query.trim());
}

/// Settings window size for a monitor in logical pixels.
function settingsLayout(width, height) {
  const contentWidth = Math.min(Math.max(320, width - 48), clamp(width * 0.48, 720, 820));
  const contentHeight = Math.min(Math.max(240, height - 80), clamp(height * 0.78, 600, 920));
  return {
    width: Math.round(contentWidth), height: Math.round(contentHeight),
    minimumWidth: Math.round(Math.min(680, contentWidth)), minimumHeight: Math.round(Math.min(560, contentHeight)),
    scale: clamp(height / 900, 1, 1.15),
  };
}

/// Keeps a rectangle inside an area; both use { x, y, width, height }.
function fit(rect, area) {
  return {
    x: Math.max(area.x, Math.min(rect.x, area.x + area.width - rect.width)),
    y: Math.max(area.y, Math.min(rect.y, area.y + area.height - rect.height)),
  };
}

/// The area containing the point, otherwise the nearest one.
function areaAt(areas, x, y) {
  const distance = a => Math.hypot(x - clamp(x, a.x, a.x + a.width), y - clamp(y, a.y, a.y + a.height));
  return areas.reduce((best, area) => distance(area) < distance(best) ? area : best);
}

function randomWalk(rect, area, now) {
  const span = (start, size, own) => start + 24 + Math.random() * Math.max(0, size - own - 48);
  return {
    x: span(area.x, area.width, rect.width),
    y: span(area.y, area.height, rect.height),
    speed: 38 + Math.random() * 24,
    until: now + 6 + Math.random() * 8,
  };
}
