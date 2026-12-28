"""python3 -m unittest discover -s quickshell"""
import io
import json
import os
import socket
import sqlite3
import struct
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

import backend


class BackendTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)

    def process(self, pid, name, exe, environ=b"HOME=/h\0"):
        folder = self.root / "proc" / str(pid)
        (folder / "fd").mkdir(parents=True)
        (folder / "comm").write_text(name + "\n")
        (folder / "environ").write_bytes(environ)
        (folder / "exe").symlink_to(exe)
        return folder

    def test_processes_are_classified(self):
        self.process(1, "claude", "/usr/bin/node")
        self.process(2, "2.1.9", "/h/.local/share/claude/versions/2.1.9", b"A=1\0ORCA_PANE_KEY=x\0")
        self.process(3, "codex", "/usr/bin/codex")
        self.process(4, "orca", "/usr/bin/python3", b"XORCA_A=1\0")
        self.assertEqual(sorted(backend.processes(self.root / "proc")),
                         [(1, "Claude", False), (2, "Claude", True), (3, "Codex", False)])

    def test_codex_title_and_incremental_activity(self):
        rollout = self.root / "sessions/2026/r.jsonl"
        rollout.parent.mkdir(parents=True)
        event = lambda kind: json.dumps({"type": "event_msg", "payload": {"type": kind}}) + "\n"
        rollout.write_text(event("task_started") + "x" * 100_000 + "\n" + event("task_comp")[:-9])
        with sqlite3.connect(self.root / "state_5.sqlite") as db:
            db.execute("CREATE TABLE threads (id, title, rollout_path)")
            db.execute("INSERT INTO threads VALUES ('t1', 'Fix it', ?)", (str(rollout),))
        db.close()
        folder = self.process(9, "codex", "/usr/bin/codex")
        (folder / "fd/3").symlink_to(rollout)
        (folder / "fd/4").symlink_to("/dev/null")
        paths = backend.rollouts(9, self.root / "proc")
        self.assertEqual(paths, [str(rollout)])
        reader = backend.CodexActivity()
        item = backend.codex_session(paths[0], reader, False)
        self.assertEqual((item["id"], item["title"], item["activity"]), ("codex:t1", "Fix it", "Generating"))
        rollout.write_text(event("task_started") + event("exec_approval_request"))
        self.assertEqual(reader.read(str(rollout)), "Awaiting Approval")
        with rollout.open("a") as file:
            file.write(event("task_complete"))
        self.assertEqual(reader.read(str(rollout)), "Completed")

    def test_orca_snapshot(self):
        agent = lambda **values: {"paneKey": "p", "agentType": "claude", **values}
        rows = [agent(conversationName="A", activity={"status": "blocked"}),
                agent(state="done", mainAgent={"outcome": "failure"}),
                agent(state="working", workingMode="monitoring"),
                agent(activity={"listed": False}), agent(agentType="other")]
        data = {"ok": True, "result": {"worktrees": [
            {"worktreeId": "w", "agents": rows}, {"worktreeId": "z", "isArchived": True, "agents": rows}]}}
        self.assertEqual([s["activity"] for s in backend.parse_orca(json.dumps(data))],
                         ["Awaiting Approval", "Failed", "Monitoring Background Tasks"])
        self.assertIsNone(backend.parse_orca('{"ok": false}'))
        self.assertIsNone(backend.parse_orca("not json"))

    def test_plain_orca_is_never_run(self):
        with mock.patch.dict(os.environ), mock.patch("shutil.which", return_value=None) as which:
            os.environ.pop("ORCA_CLI_COMMAND", None)
            self.assertIsNone(backend.run_orca("worktree", "ps"))
            which.assert_called_once_with("orca-ide")

    def test_pets_and_sound_roles(self):
        def pet(name, height, **manifest):
            folder = self.root / "pets" / name
            folder.mkdir(parents=True)
            (folder / "s.png").write_bytes(b"\x89PNG\r\n\x1a\n\0\0\0\rIHDR" + struct.pack(">II", 1536, height) + b"\0" * 9)
            (folder / "pet.json").write_text(json.dumps({"spritesheetPath": "s.png", **manifest}))
        pet("cat", 2288, displayName=" Cat ")
        pet("old", 1872)
        pet("bad-size", 100)
        pet("wrong-version", 1872, spriteVersionNumber=2)
        pet("escape", 1872, spritesheetPath="../cat/s.png")
        sounds = self.root / "pet-sounds/cat"
        sounds.mkdir(parents=True)
        (sounds / "a b.wav").touch()
        with mock.patch.object(backend, "CODEX_HOME", self.root):
            self.assertEqual([(p["id"], p["name"], p["version"]) for p in backend.pets()["pets"]],
                             [("cat", "Cat", 2), ("old", "old", 1)])
            read = lambda: backend.load_sounds("cat")["sounds"][0]
            self.assertEqual((read()["click"], read()["alert"]), (True, False))
            backend.set_sound_role("cat", "a b.wav", "click", False)
            backend.set_sound_role("cat", "a b.wav", "alert", True)
            self.assertEqual((read()["click"], read()["alert"]), (False, True))
            (sounds / ".sound-roles.json").write_text("broken")
            with self.assertRaises(ValueError):
                backend.set_sound_role("cat", "a b.wav", "click", True)
            self.assertEqual((sounds / ".sound-roles.json").read_text(), "broken")
            with self.assertRaises(ValueError):
                backend.sound_folder("../x")

    def test_alert_pools_and_import(self):
        source = self.root / "new.wav"
        source.write_bytes(b"RIFF\0\0\0\0WAVE")
        fake = self.root / "fake.mp3"
        fake.write_bytes(b"<html>not audio")
        folder = self.root / "pet-sounds/cat"
        with mock.patch.object(backend, "CODEX_HOME", self.root):
            with self.assertRaises(ValueError):
                backend.add_sounds("cat", "alert", "", [source, fake])
            self.assertFalse(folder.exists())
            backend.add_sounds("cat", "alert", "", [source])
            source.write_bytes(b"RIFF\1\0\0\0WAVE")
            backend.add_sounds("cat", "click", "", [source])
            self.assertEqual((folder / "new.wav").read_bytes()[4], 0, "existing files are kept")
            state = backend.load_sounds("cat")
            self.assertEqual(sorted((s["click"], s["alert"]) for s in state["sounds"]), [(False, True), (True, False)])
            backend.set_sound_role("cat", "new.wav", "alert", False, "Failed")
            state = backend.load_sounds("cat")
            self.assertEqual(state["alertsByActivity"], {"Failed": []})
            self.assertTrue(next(s for s in state["sounds"] if s["name"] == "new.wav")["alert"])
            backend.use_default_pool("cat", "Failed")
            self.assertEqual(backend.load_sounds("cat")["alertsByActivity"], {})

    def test_orca_messages(self):
        sessions = [{"id": "orca:w:pane"}, {"id": "orca:w:structured-agent-session-S:x"}]
        row = lambda n, **v: {"id": f"m{n}", "sequence": n, "type": "status", "from_handle": "a",
                              "to_handle": "b", "sender_pane_key": "pane", **v}
        def inbox(*rows):
            return json.dumps({"ok": True, "result": {"messages": rows}})
        tracker = backend.OrcaMessages()
        self.assertEqual(tracker.observe(inbox(row(1)), sessions), [])
        self.assertEqual(tracker.observe(inbox(
            row(5, type="worker_done"), row(4, to_handle="a"), row(3, sender_pane_key="gone"),
            row(6, sender_pane_key=None, from_handle="orca_session_id:S"), row(2), row(1)), sessions),
            ["orca:w:pane", "orca:w:structured-agent-session-S:x"])
        self.assertEqual(tracker.observe(inbox(row(6)), sessions), [])
        self.assertIsNone(tracker.observe("", sessions))
        self.assertEqual(tracker.observe(inbox(row(9)), sessions), [], "fresh baseline")

    def test_default_pets_from_asar(self):
        sheet = (b"RIFF\0\0\0\0WEBPVP8X" + b"\0" * 8 + (1535).to_bytes(3, "little") + (1871).to_bytes(3, "little"))
        node = {"size": len(sheet), "offset": "3"}
        header = json.dumps({"files": {"webview": {"files": {"assets": {"files": {
            "rocky-spritesheet-v4-ab.webp": node, "other-spritesheet-v4-ab.webp": node}}}}}}).encode()
        padded = header + b"\0" * (-len(header) % 4)
        archive = self.root / "app.asar"
        archive.write_bytes(struct.pack("<IIII", 4, len(padded) + 8, len(padded) + 4, len(header)) + padded + b"abc" + sheet)
        with mock.patch.object(backend, "CACHE", self.root / "cache"), \
                mock.patch.object(backend, "CODEX_HOME", self.root):
            pet, = backend.default_pets(archive)
        self.assertEqual((pet["id"], pet["name"], pet["version"]), ("codex-default-rocky", "Rocky", 1))
        self.assertEqual(next((self.root / "cache").iterdir()).read_bytes(), sheet)

    def test_watch_stops_with_the_shell(self):
        done = subprocess.run([sys.executable, backend.__file__, "watch"], input=b"messages on\n", timeout=20,
                              capture_output=True, env={**os.environ, "XDG_STATE_HOME": str(self.root)})
        self.assertEqual(done.returncode, 0)
        self.assertIn("diagnostics", json.loads(done.stdout.splitlines()[0]))

    def test_webp_sizes(self):
        def size(chunk, body):
            path = self.root / "x.webp"
            path.write_bytes((b"RIFF\0\0\0\0WEBP" + chunk + b"\0\0\0\0" + body).ljust(40, b"\0"))
            return backend.image_size(path)
        little = lambda value, count: value.to_bytes(count, "little")
        self.assertEqual(size(b"VP8X", b"\0" * 4 + little(1535, 3) + little(2287, 3)), (1536, 2288))
        self.assertEqual(size(b"VP8L", b"\x2f" + little(1535 | 1871 << 14, 4)), (1536, 1872))
        self.assertEqual(size(b"VP8 ", b"\0" * 6 + little(1536, 2) + little(1872, 2)), (1536, 1872))

    def test_display_uses_registry_and_live_socket_not_desktop_name(self):
        layer = "zwlr_layer_shell_v1"
        with mock.patch.object(backend, "wayland_globals") as registry, \
                mock.patch.dict(os.environ, XDG_RUNTIME_DIR=str(self.root), HYPRLAND_INSTANCE_SIGNATURE="test"):
            registry.return_value = set()
            self.assertEqual(backend.display_mode(), "window")
            registry.return_value = {layer, "hyprland_surface_manager_v1"}
            self.assertEqual(backend.display_mode(), "layer")
            path = backend.hypr_socket()
            path.parent.mkdir(parents=True)
            with socket.socket(socket.AF_UNIX) as server:
                server.bind(str(path))
                self.assertEqual(backend.display_mode(), "hyprland")
                registry.return_value = {layer}
                self.assertEqual(backend.display_mode(), "layer")

    def test_wayland_registry_round_trip(self):
        def event(sender, payload):
            return struct.pack("=II", sender, (len(payload) + 8) << 16) + payload
        name = b"zwlr_layer_shell_v1\0"
        data = event(2, struct.pack("=II", 5, len(name)) + name + struct.pack("=I", 4))
        data += event(3, struct.pack("=I", 7))
        with mock.patch.object(socket, "socket") as factory:
            client = factory.return_value.__enter__.return_value
            client.makefile.return_value = io.BytesIO(data)
            self.assertEqual(backend.wayland_globals(), {"zwlr_layer_shell_v1"})
            client.makefile.return_value = io.BytesIO(data[:-1])
            with self.assertRaises(EOFError):
                backend.wayland_globals()

    def test_cursor_slows_down_when_stationary_and_resumes_on_movement(self):
        with mock.patch.object(backend, "hypr_socket", return_value="test"), \
                mock.patch.object(socket, "socket") as factory, \
                mock.patch.object(backend.time, "monotonic", side_effect=[0, 0, 1, 1.1]), \
                mock.patch.object(backend.time, "sleep", side_effect=[None, None, StopIteration]) as sleep, \
                mock.patch("builtins.print"):
            factory.return_value.__enter__.return_value.recv.side_effect = [b"1,2", b"1,2", b"1,3"]
            with self.assertRaises(StopIteration):
                backend.cursor()
            self.assertEqual(sleep.call_args_list, [mock.call(1 / 30), mock.call(0.125), mock.call(1 / 30)])

    def test_cursor_reads_hyprland_socket(self):
        with tempfile.TemporaryDirectory(dir="/tmp") as runtime:  # socket paths must be short
            folder = Path(runtime, "hypr/i")
            folder.mkdir(parents=True)
            with socket.socket(socket.AF_UNIX) as server:
                server.bind(str(folder / ".socket.sock"))
                server.listen()
                server.settimeout(10)
                process = subprocess.Popen(
                    [sys.executable, backend.__file__, "cursor"], stdout=subprocess.PIPE, text=True,
                    env={**os.environ, "XDG_RUNTIME_DIR": runtime, "HYPRLAND_INSTANCE_SIGNATURE": "i"})
                try:
                    client, _ = server.accept()
                    with client:
                        self.assertEqual(client.recv(64), b"cursorpos")
                        client.sendall(b"-12, 340")
                    self.assertEqual(process.stdout.readline(), "-12 340\n")
                finally:
                    process.kill()
                    process.communicate()


if __name__ == "__main__":
    unittest.main()
