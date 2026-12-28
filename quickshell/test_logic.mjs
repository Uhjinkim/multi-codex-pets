// node --test quickshell/test_logic.mjs
import assert from "node:assert/strict";
import { readdirSync, readFileSync } from "node:fs";
import test from "node:test";

const source = readFileSync(new URL("logic.js", import.meta.url), "utf8").replace(".pragma library", "");
const logic = new Function(`${source}
return { parseStrings, parseSettings, lookFrame, createShakeTracker, assignSessions, createNotifier,
  alertSounds, originalCells, resolveCell, swapCells, flipCell, validCells, soundSearchURL, petSearchURL, settingsLayout, fit, areaAt, DEFAULTS };`)();

const session = (id, kind, activity = "Generating") => ({ id, kind, activity });

test("look directions run clockwise from 12 o'clock", () => {
  const at = (dx, dy) => logic.lookFrame(dx, dy, 10);
  assert.deepEqual(at(0, -50), { row: 9, column: 0 });
  assert.deepEqual(at(50, 0), { row: 9, column: 4 });
  assert.deepEqual(at(0, 50), { row: 10, column: 0 });
  assert.deepEqual(at(-50, 0), { row: 10, column: 4 });
  assert.equal(at(5, 5), null);
  assert.equal(at(NaN, 0), null);
});

test("shaking looks for two seconds", () => {
  const update = logic.createShakeTracker();
  let time = 0;
  const move = x => update(x, 0, time += 0.1);
  assert.deepEqual([0, 50, 0, 50, 0].map(move), [false, false, false, false, true]);
  for (let i = 0; i < 18; i++) assert.equal(move(0), true);
  for (let i = 0; i < 3; i++) move(0);
  assert.equal(move(0), false);
});

test("sessions are assigned by mode", () => {
  const sessions = [session("a", "Claude"), session("b", "Codex"), session("c", "Codex")];
  const assign = routing => Object.values(logic.assignSessions(
    { ...logic.DEFAULTS.routing, ...routing }, ["1", "2", "3"], sessions)).map(s => s?.id);
  assert.deepEqual(assign({}), ["b", "a", "b"]);
  assert.deepEqual(assign({ mode: "single", single: "c" }), ["c", "c", "c"]);
  assert.deepEqual(assign({ mode: "perPet", perPet: { 1: "c", 2: "gone" } }), ["c", undefined, "b"]);
  assert.equal(logic.assignSessions(logic.DEFAULTS.routing, ["1"], [])["1"], null);
});

test("alerts fire only on known changes", () => {
  const notifier = logic.createNotifier();
  let now = 0;
  const step = (id, activity) => notifier.changed({ pet: session(id, "Codex", activity) }, ["Completed", "Failed"], 5, now);
  assert.deepEqual(step("a", "Completed"), []);
  assert.deepEqual(step("a", "Generating"), []);
  assert.deepEqual(step("a", "Status Unknown"), []);
  assert.deepEqual(step("a", "Completed"), ["pet"]);
  step("a", "Generating");
  assert.deepEqual(step("a", "Completed"), [], "cooldown");
  step("a", "Generating");
  now = 10;
  assert.deepEqual(step("b", "Completed"), [], "reassignment");
  step("b", "Generating");
  notifier.reset();
  assert.deepEqual(step("b", "Completed"), [], "reset");
});

test("Orca messages notify only pets already on the sender", () => {
  const notifier = logic.createNotifier();
  const step = (id, senders, now) => notifier.messages({ pet: session(id, "Orca"), idle: null }, senders, 5, now);
  assert.deepEqual(step("a", ["a"], 0), []);
  assert.deepEqual(step("a", ["b"], 1), []);
  assert.deepEqual(step("a", ["a"], 2), ["pet"]);
  assert.deepEqual(step("a", ["a"], 3), [], "cooldown");
  assert.deepEqual(step("b", ["b"], 20), [], "reassignment");
});

test("direction frames can be rearranged", () => {
  let cells = logic.originalCells();
  assert.deepEqual(logic.resolveCell(cells, 9, 3), { row: 9, column: 3, mirrored: false });
  cells = logic.flipCell(logic.swapCells(cells, 0, 9), 0);
  assert.deepEqual(logic.resolveCell(cells, 1, 0), { row: 2, column: 1, mirrored: true });
  assert.deepEqual(logic.resolveCell(cells, 0, 0), { row: 0, column: 0, mirrored: false });
  assert.deepEqual(logic.swapCells(cells, 0, 20), cells);
  assert.ok(logic.validCells(cells));
  assert.ok(!logic.validCells(cells.slice(1)));
  assert.ok(!logic.validCells(cells.map(() => cells[0])));
});

test("catalog searches are encoded", () => {
  assert.equal(logic.soundSearchURL(" a+b &c "), "https://www.myinstants.com/ko/search/?name=a%2Bb%20%26c");
  assert.equal(logic.petSearchURL("피카"), "https://codex-pets.net/#/?q=%ED%94%BC%EC%B9%B4");
});

test("the settings window fits the monitor", () => {
  assert.deepEqual(logic.settingsLayout(1920, 1080),
    { width: 820, height: 842, minimumWidth: 680, minimumHeight: 560, scale: 1.15 });
  const small = logic.settingsLayout(640, 480);
  assert.deepEqual([small.width, small.height, small.minimumWidth], [592, 400, 592]);
});

test("state overrides replace the default alert pool", () => {
  const pet = { alertsByActivity: { Failed: ["b"] }, sounds: [{ name: "a", alert: true }, { name: "b", alert: false }] };
  assert.deepEqual(logic.alertSounds(pet, "Failed").map(s => s.name), ["b"]);
  assert.deepEqual(logic.alertSounds(pet, "Completed").map(s => s.name), ["a"]);
});

test("pets stay inside the nearest monitor", () => {
  const areas = [{ x: 0, y: 30, width: 100, height: 70 }, { x: 100, y: 0, width: 200, height: 100 }];
  assert.equal(logic.areaAt(areas, 150, 50), areas[1]);
  assert.equal(logic.areaAt(areas, -500, 50), areas[0]);
  assert.deepEqual(logic.fit({ x: 95, y: 0, width: 20, height: 20 }, areas[0]), { x: 80, y: 30 });
});

test("settings merge defaults and reject damaged files", () => {
  assert.deepEqual(logic.parseSettings(""), logic.DEFAULTS);
  const saved = logic.parseSettings('{"scale":2,"routing":{"mode":"single"}}');
  assert.deepEqual([saved.scale, saved.cooldown, saved.routing.perPet], [2, 5, {}]);
  for (const text of ["{", "[]", "null"]) assert.throws(() => logic.parseSettings(text));
});

test("every shared Korean string is parsed", () => {
  const text = readFileSync(new URL("ko.strings", import.meta.url), "utf8");
  const table = logic.parseStrings(text);
  assert.equal(Object.keys(table).length, new Set(text.match(/^".*?" =/gm)).size);
  const known = new Set([...Object.keys(table), ...source.matchAll(/^  "(.+?)":/gm).map(m => m[1])]);
  const folder = new URL(".", import.meta.url);
  for (const file of readdirSync(folder).filter(name => name.endsWith(".qml"))) {
    const qml = readFileSync(new URL(file, folder), "utf8");
    for (const [, key] of qml.matchAll(/\btr\("([^"]+)"/g)) assert.ok(known.has(key), `${file}: ${key}`);
  }
});

test("only functions of Qt's JavaScript engine are used", () => {
  const folder = new URL(".", import.meta.url);
  for (const file of readdirSync(folder).filter(name => /\.(qml|js)$/.test(name)))
    assert.doesNotMatch(readFileSync(new URL(file, folder), "utf8"),
      /\.(flatMap|flat|matchAll|replaceAll|fromEntries|at|findLast|toSorted)\(/, file);
});

test("invalid settings fields cannot break rendering or routing", () => {
  assert.deepEqual(logic.parseSettings('{"pets":null,"selected":42}'), logic.DEFAULTS);
  const saved = logic.parseSettings(JSON.stringify({
    mode: "bad", animation: "constructor", cursor: "never", muted: "yes", scale: 20,
    clickVolume: -4, cooldown: 150, selected: ["a", "a"], notify: ["Completed", null],
    routing: { mode: "perPet", single: {}, perPet: { a: "valid", b: 3 } },
    sessionAnimations: { Failed: "bad", Completed: "idle" },
    pets: { a: { x: 12, y: null, volume: -1, locked: 1, cursor: "Always",
      label: { size: 100, opacity: -1, color: "bad" },
      direction: { hash: "old", cells: Array(32).fill(null) } }, b: null },
  }));
  assert.deepEqual([saved.mode, saved.animation, saved.cursor, saved.muted], ["sessions", "idle", "Always", false]);
  assert.deepEqual([saved.scale, saved.clickVolume, saved.cooldown], [2, 0, 60]);
  assert.deepEqual(saved.selected, ["a"]);
  assert.deepEqual(saved.notify, ["Completed"]);
  assert.deepEqual(saved.routing, { mode: "perPet", single: null, perPet: { a: "valid" } });
  assert.deepEqual(saved.sessionAnimations, { Completed: "idle" });
  assert.deepEqual(saved.pets, { a: { volume: 0, cursor: "Always",
    label: { size: 28, opacity: 0, position: "Hidden" } } });
});

test("window positions, desktop positions and direction edits survive a restart", () => {
  const pet = { x: -750, y: 12, windowX: 123, windowY: 5, locked: false,
    direction: { hash: "sheet", cells: logic.flipCell(logic.originalCells(), 3) } };
  const saved = logic.parseSettings(JSON.stringify({ pets: { pet }, clickThrough: true, selected: [] }));
  assert.deepEqual(saved.pets.pet, pet);
  assert.deepEqual(saved.selected, []);
  assert.equal(saved.clickThrough, true);
});
