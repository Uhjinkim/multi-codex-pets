#!/usr/bin/env python3
"""Local data source for the Quickshell pets. Prints JSON lines; provider files are never changed.

Ports the Swift services: AgentSessionMetadata, CodexActivityReader, OrcaMessageTracker,
PetPackageLoader, CodexDefaultPetLoader and PetSoundLibrary.
"""
import hashlib
import json
import mmap
import os
import select
import shutil
import socket
import sqlite3
import struct
import subprocess
import sys
import time
import uuid
from pathlib import Path

HOME = Path.home()
CODEX_HOME = Path(os.environ.get("CODEX_HOME", "").strip() or HOME / ".codex")
CLAUDE_HOME = Path(os.environ.get("CLAUDE_CONFIG_DIR") or HOME / ".claude")
STATE_HOME = Path(os.environ.get("XDG_STATE_HOME") or HOME / ".local/state") / "multi-codex-pets"
SOUND_EXTENSIONS = {".wav", ".mp3", ".m4a", ".aif", ".aiff", ".caf", ".ogg", ".flac"}
MAX_LINE = 65_536
CACHE = Path(os.environ.get("XDG_CACHE_HOME") or HOME / ".cache") / "multi-codex-pets"
DEFAULT_PETS = {"codex": "Codex", "dewey": "Dewey", "fireball": "Fireball", "rocky": "Rocky",
                "seedy": "Seedy", "stacky": "Stacky", "bsod": "BSOD", "null-signal": "Null Signal"}

AGENTS = {"codex": "Codex", "claude": "Claude", "orca": "Orca", "antigravity": "Antigravity"}
ACTIVITIES = {
    "Generating": "running generating working busy in_progress thinking tool_running cascade_run_status_running",
    "Monitoring Background Tasks": "monitoring",
    "Interrupted": "interrupted",
    "Status Unverified": "unconfirmed unverifiable",
    "Awaiting Approval": "approval blocked awaiting_approval permission permission_prompt needs-approval needs_approval",
    "Waiting for Input": "idle waiting waiting_for_input needs-input needs_input cascade_run_status_idle",
    "Completed": "completed done success",
    "Failed": "error failed failure",
    "Status Unknown": "",
}
CODEX_EVENTS = {
    "task_started": "Generating", "turn_started": "Generating",
    "task_complete": "Completed", "task_completed": "Completed", "turn_completed": "Completed",
    "turn_aborted": "Waiting for Input",
    "approval_request": "Awaiting Approval", "request_approval": "Awaiting Approval",
    "exec_approval_request": "Awaiting Approval", "apply_patch_approval_request": "Awaiting Approval",
}


def activity(value):
    value = str(value or "").lower()
    return next((name for name, words in ACTIVITIES.items() if value in words.split()), "Status Unknown")


def session(id, agent, title, state, orca=False, pid=None):
    """`state` is an activity name or a raw provider state."""
    name = state if state in ACTIVITIES else activity(state)
    return {"id": id, "agent": agent, "kind": "Orca" if orca else agent, "pid": pid,
            "title": str(title or "").strip(), "activity": name,
            "raw": str(state or "") if name == "Status Unknown" and state != name else ""}


# --- Sessions ---------------------------------------------------------------

def processes(proc=Path("/proc")):
    """Yields (pid, agent, hosted by Orca) for the user's own agent processes."""
    for entry in proc.iterdir():
        if not entry.name.isdigit():
            continue
        try:
            name = (entry / "comm").read_text().strip().lower()
            exe = os.readlink(entry / "exe")
            environ = b"\0" + (entry / "environ").read_bytes()
        except OSError:
            continue  # exited, or owned by another user
        if name == "claude" or "/claude/versions/" in exe:
            agent = "Claude"
        elif name == "codex" or os.path.basename(exe) == "codex":
            agent = "Codex"
        elif name.startswith(("antigravity", "language_server")):
            agent = "Antigravity"
        else:
            continue
        # Orca exports ORCA_* to every terminal and agent it hosts.
        yield int(entry.name), agent, b"\0ORCA_" in environ


def query(database, sql, *values):
    try:
        db = sqlite3.connect(f"{database.as_uri()}?mode=ro", uri=True, timeout=0.1)
        try:
            return db.execute(sql, values).fetchall()
        finally:
            db.close()
    except sqlite3.Error:
        return []


class CodexActivity:
    """Follows a rollout incrementally; only newly appended bytes are read."""

    def __init__(self):
        self.cursors = {}

    def read(self, path):
        try:
            with open(path, "rb") as file:
                info = os.fstat(file.fileno())
                inode, offset, state = self.cursors.get(path, (info.st_ino, 0, "Status Unknown"))
                if inode != info.st_ino or offset > info.st_size:
                    offset, state = 0, "Status Unknown"
                file.seek(offset)
                for line in file:
                    if not line.endswith(b"\n"):
                        break  # still being written; read it again next time
                    offset += len(line)
                    state = self.lifecycle(line) or state
        except OSError:
            self.cursors.pop(path, None)
            return "Status Unknown"
        self.cursors[path] = (info.st_ino, offset, state)
        return state

    @staticmethod
    def lifecycle(line):
        if len(line) > MAX_LINE or b'"event_msg"' not in line:
            return None
        try:
            record = json.loads(line)
            return CODEX_EVENTS.get(record["payload"]["type"]) if record["type"] == "event_msg" else None
        except (ValueError, KeyError, TypeError):
            return None


def claude_sessions(pid, orca):
    try:
        data = json.loads((CLAUDE_HOME / "sessions" / f"{pid}.json").read_text())
        if data["pid"] != pid:
            return []
        return [session(f"claude:{data['sessionId']}", "Claude", data.get("name"),
                        data.get("status"), orca, pid)]
    except (OSError, ValueError, KeyError, TypeError):
        return []


def rollouts(pid, proc=Path("/proc")):
    paths = set()
    try:
        for fd in (proc / str(pid) / "fd").iterdir():
            try:
                path = os.readlink(fd)
            except OSError:
                continue
            if "/sessions/" in path and path.endswith(".jsonl"):
                paths.add(path)
    except OSError:
        pass
    return sorted(paths)


def codex_session(path, reader, orca, pid=None):
    base = Path(path[: path.rindex("/sessions/")])
    databases = [p for p in base.glob("state_*.sqlite") if p.stem[6:].isdigit()]
    for database in sorted(databases, key=lambda p: int(p.stem[6:]), reverse=True):
        for title in ("COALESCE(NULLIF(name, ''), title)", "title"):
            rows = query(database, f"SELECT id, {title} FROM threads WHERE rollout_path = ? LIMIT 1", path)
            if rows:
                return session(f"codex:{rows[0][0]}", "Codex", rows[0][1], reader.read(path), orca, pid)
    return None


def antigravity_sessions(orca, pid):
    rows = query(HOME / ".gemini/antigravity/conversation_summaries.db",
                 "SELECT conversation_id, title, status FROM conversation_summaries "
                 "WHERE killed = 0 AND not_fully_idle = 1")
    return [session(f"antigravity:{id}", "Antigravity", title, state, orca, pid)
            for id, title, state in rows]


def orca_state(row, detail):
    if detail.get("status") is not None:
        return detail["status"]
    state = row.get("state")
    if state == "working" and row.get("workingMode") == "monitoring":
        return "monitoring"
    if state == "done":
        outcome = (row.get("mainAgent") or {}).get("outcome")
        states = {"failure": "failed", "cancellation": "interrupted", "unconfirmed": "unconfirmed"}
        return states.get(outcome) or ("interrupted" if row.get("interrupted") is True else state)
    return state


def parse_orca(text):
    """Returns None when the response is not a usable session snapshot."""
    try:
        data = json.loads(text)
        if data["ok"] is not True:
            return None
        result = []
        for workspace in data["result"]["worktrees"]:
            if workspace.get("isArchived") is True:
                continue
            for row in workspace.get("agents") or []:
                detail = row.get("activity") or {}
                agent = AGENTS.get(str(row.get("agentType")).lower())
                if not agent or not row.get("paneKey") or detail.get("listed") is False:
                    continue
                title = row.get("conversationName") or row.get("displayName") or detail.get("title")
                result.append(session(f"orca:{workspace['worktreeId']}:{row['paneKey']}", agent, title,
                                      orca_state(row, detail), True))
        return result
    except (ValueError, KeyError, TypeError, AttributeError):
        return None


def run_orca(*arguments):
    # Never guess plain "orca" here: on Linux that is usually the GNOME screen reader.
    cli = shutil.which(os.environ.get("ORCA_CLI_COMMAND") or "orca-ide")
    if not cli:
        return None
    try:
        done = subprocess.run([cli, *arguments, "--json"], stdin=subprocess.DEVNULL,
                              capture_output=True, timeout=2)
    except (OSError, subprocess.TimeoutExpired):
        return None
    return done.stdout if done.returncode == 0 else None


class OrcaMessages:
    """Reports outgoing messages newer than the first snapshot; bodies are never kept."""

    def __init__(self):
        self.last = None

    def observe(self, text, sessions):
        previous, self.last = self.last, None
        try:
            data = json.loads(text)
            if data["ok"] is not True:
                return None
            rows = sorted(data["result"]["messages"], key=lambda row: row["sequence"])
            self.last = rows[-1]["sequence"] if rows else 0
            if previous is None or self.last < previous:
                return []
            senders, seen = [], set()
            for row in rows:
                if row["sequence"] <= previous or not row["id"] or row["id"] in seen:
                    continue
                seen.add(row["id"])
                if (row["type"] not in ("status", "handoff", "dispatch", "question")
                        or not row["to_handle"] or row["from_handle"] == row["to_handle"]):
                    continue
                pane, prefix = row.get("sender_pane_key"), "orca_session_id:"
                identity = row["from_handle"].removeprefix(prefix)
                if pane:
                    found = [s["id"] for s in sessions if s["id"].endswith(f":{pane}")]
                elif identity and row["from_handle"].startswith(prefix):
                    found = [s["id"] for s in sessions if f":structured-agent-session-{identity}:" in s["id"]]
                else:
                    continue
                if len(found) == 1:  # an ambiguous sender is ignored
                    senders.append(found[0])
            return senders
        except (ValueError, KeyError, TypeError, AttributeError):
            self.last = None
            return None


def scan(reader, messages=None):
    """`messages` is an OrcaMessages tracker, or None when message alerts are off."""
    found, diagnostics, unlinked, senders = {}, set(), [], []
    hosted = False
    for pid, agent, orca in sorted(processes()):
        hosted |= orca
        if agent == "Claude":
            sessions = claude_sessions(pid, orca)
            if not sessions:
                diagnostics.add("Claude session metadata is unavailable for some processes.")
        elif agent == "Codex":
            sessions = []
            for path in rollouts(pid):
                item = codex_session(path, reader, orca, pid)
                if item:
                    sessions.append(item)
                else:
                    diagnostics.add("Codex title database is unavailable or its schema has changed.")
        else:
            sessions = antigravity_sessions(orca, pid)
        if not sessions:
            unlinked.append({"agent": agent, "pid": pid, "orca": orca})
        for item in sessions:
            found.setdefault(item["id"], item)
    snapshot = parse_orca(run_orca("worktree", "ps") or "")
    if snapshot:
        # Orca's pane identities are more precise than a shared provider process.
        found = {id: item for id, item in found.items() if item["kind"] != "Orca"}
        found.update((item["id"], item) for item in snapshot)
        unlinked = [item for item in unlinked if not item["orca"]]
    elif snapshot is None and hosted:
        diagnostics.add("Orca session API is unavailable. Check the running app and CLI access.")
    if messages and snapshot:
        # shortcut: inspects the latest 200 records; use a cursor API if bursts exceed a scan window.
        inbox = run_orca("orchestration", "inbox", "--limit", "200", "--full")
        senders = messages.observe(inbox or "", snapshot)
        if senders is None:
            diagnostics.add("Orca message history is unavailable. "
                            "Message alerts will resume from a fresh baseline.")
    elif messages:
        messages.last = None
    order = list(ACTIVITIES)
    sessions = sorted(found.values(),
                      key=lambda s: (s["kind"], order.index(s["activity"]), s["title"].lower(), s["id"]))
    return {"sessions": sessions, "diagnostics": sorted(diagnostics), "unlinked": unlinked,
            "senders": senders or []}


def watch():
    """Scans every two seconds. Commands on stdin: `refresh`, `messages on`, `messages off`."""
    STATE_HOME.mkdir(parents=True, exist_ok=True)
    reader, messages = CodexActivity(), None
    while True:
        try:
            result = scan(reader, messages)
        except OSError as error:
            result = {"failed": True, "diagnostics": ["Process inspection is unavailable."]}
            print(error, file=sys.stderr)
        print(json.dumps(result), flush=True)
        if select.select([0], [], [], 2)[0]:
            commands = os.read(0, 4096)
            if not commands:
                return  # the shell is gone
            for command in commands.split(b"\n"):
                if command.startswith(b"messages "):
                    messages = OrcaMessages() if command == b"messages on" else None


# --- Pets and sounds --------------------------------------------------------

def image_size(path):
    """PNG or WebP dimensions from the file header."""
    with open(path, "rb") as file:
        head = file.read(30)
    if head[:8] == b"\x89PNG\r\n\x1a\n" and len(head) >= 24:
        return int.from_bytes(head[16:20], "big"), int.from_bytes(head[20:24], "big")
    if head[:4] == b"RIFF" and head[8:12] == b"WEBP" and len(head) == 30:
        if head[12:16] == b"VP8X":
            return int.from_bytes(head[24:27], "little") + 1, int.from_bytes(head[27:30], "little") + 1
        if head[12:16] == b"VP8L":
            bits = int.from_bytes(head[21:25], "little")
            return (bits & 0x3FFF) + 1, (bits >> 14 & 0x3FFF) + 1
        if head[12:16] == b"VP8 ":
            return (int.from_bytes(head[26:28], "little") & 0x3FFF,
                    int.from_bytes(head[28:30], "little") & 0x3FFF)
    return None


def text(value):
    return value.strip() if isinstance(value, str) else ""


def sheet_hash(path):
    with open(path, "rb") as file:
        return hashlib.file_digest(file, "sha256").hexdigest()


def codex_archive():
    """Codex's app.asar, from CODEX_APP_PATH or the usual Linux locations."""
    override = os.environ.get("CODEX_APP_PATH", "").strip()
    names = ("codex-desktop", "codex-app", "openai-codex", "Codex", "codex")
    parents = (Path("/opt"), Path("/usr/lib"), Path("/usr/share"), HOME / ".local/share", HOME / ".local/opt")
    for app in [Path(override)] if override else [p / n for p in parents for n in names]:
        for inner in ("resources/app.asar", "Contents/Resources/app.asar", "app.asar"):
            if (app / inner).is_file():
                return app / inner
        if override and app.is_file():
            return app
    return None


def default_pets(archive):
    """Codex's own pets, copied to the cache because Qt cannot read inside an asar."""
    if not archive:
        return []
    found = {}
    try:
        with open(archive, "rb") as file, mmap.mmap(file.fileno(), 0, access=mmap.ACCESS_READ) as data:
            number = lambda offset: int.from_bytes(data[offset:offset + 4], "little")
            start = 8 + number(4)
            header = json.loads(data[16:16 + number(12)])
            for name, node in header["files"]["webview"]["files"]["assets"]["files"].items():
                id, marker, _ = name.partition("-spritesheet-v4-")
                if not marker or not name.endswith(".webp") or id not in DEFAULT_PETS:
                    continue
                begin = start + int(node["offset"])
                sheet = data[begin:begin + node["size"]]
                target = CACHE / f"{id}-{hashlib.sha256(sheet).hexdigest()[:16]}.webp"
                if not target.exists():
                    CACHE.mkdir(parents=True, exist_ok=True)
                    temporary = target.with_suffix(".tmp")
                    temporary.write_bytes(sheet)
                    temporary.replace(target)
                version = {(1536, 1872): 1, (1536, 2288): 2}.get(image_size(target))
                if version:
                    pet = f"codex-default-{id}"
                    found[id] = {"id": pet, "version": version, "sheet": target.as_uri(), "custom": False,
                                 "name": DEFAULT_PETS[id], **load_sounds(pet)}
    except (OSError, ValueError, KeyError, TypeError, AttributeError) as error:
        print(f"Could not read Codex pets: {error}", file=sys.stderr)
    return [found[id] for id in DEFAULT_PETS if id in found]


def load_pet(folder):
    try:
        manifest = json.loads((folder / "pet.json").read_text())
        base = os.path.abspath(folder)
        sheet = os.path.abspath(os.path.join(base, text(manifest.get("spritesheetPath")) or "spritesheet.webp"))
        if not sheet.startswith(base + os.sep):
            return None
        version = {(1536, 1872): 1, (1536, 2288): 2}.get(image_size(sheet))
        if not version or manifest.get("spriteVersionNumber") not in (None, version):
            return None
        # The timestamp makes Qt reload a replaced sheet instead of using its cache.
        url = f"{Path(sheet).as_uri()}?{os.stat(sheet).st_mtime_ns}"
    except (OSError, ValueError, AttributeError):
        return None
    return {"id": folder.name, "version": version, "sheet": url, "custom": True,
            "hash": sheet_hash(sheet), "file": sheet,
            "name": text(manifest.get("displayName")) or text(manifest.get("id")) or folder.name,
            **load_sounds(folder.name)}


def sound_folder(pet):
    if pet in ("", ".", "..") or "/" in pet or "\0" in pet:
        raise ValueError(f"invalid pet id: {pet!r}")
    return CODEX_HOME / "pet-sounds" / pet


def load_roles(folder):
    try:
        roles = json.loads((folder / ".sound-roles.json").read_text())
    except FileNotFoundError:
        roles = {}
    if not isinstance(roles, dict):
        raise ValueError("invalid sound roles")
    return {"excludedFromClick": [], "notifications": [], "notificationsByActivity": {}, **roles}


def load_sounds(pet):
    folder = sound_folder(pet)
    try:
        files = sorted(p for p in folder.iterdir()
                       if p.suffix.lower() in SOUND_EXTENSIONS and p.name[0] != "." and p.is_file())
    except OSError:
        files = []
    try:
        roles = load_roles(folder)
    except (OSError, ValueError):
        roles = {"excludedFromClick": [], "notifications": [], "notificationsByActivity": {}}
    return {"soundFolder": str(folder), "alertsByActivity": roles["notificationsByActivity"],
            "sounds": [{"name": p.name, "url": p.as_uri(), "click": p.name not in roles["excludedFromClick"],
                        "alert": p.name in roles["notifications"]} for p in files]}


def pets():
    folder = CODEX_HOME / "pets"
    folder.mkdir(parents=True, exist_ok=True)
    defaults = default_pets(codex_archive())
    taken = {pet["id"] for pet in defaults}
    found = [load_pet(p) for p in folder.iterdir()
             if p.is_dir() and p.name[0] != "." and p.name not in taken]
    return {"folder": str(folder),
            "pets": defaults + sorted(filter(None, found), key=lambda p: (p["name"].lower(), p["id"]))}


def write_atomic(path, content):
    temporary = path.with_name(path.name + ".tmp")
    temporary.write_text(content)
    temporary.replace(path)


def alert_pool(roles, key):
    """The editable pool for a state; a state starts from the default pool."""
    if not key:
        return roles["notifications"]
    return roles["notificationsByActivity"].setdefault(key, list(roles["notifications"]))


def set_member(names, name, member):
    names[:] = [n for n in names if n != name] + [name] * member


def edit_roles(pet, edit):
    folder = sound_folder(pet)
    roles = load_roles(folder)  # a damaged file raises here rather than being overwritten
    edit(roles)
    write_atomic(folder / ".sound-roles.json", json.dumps(roles))


def set_sound_role(pet, name, role, enabled, key=""):
    if role == "click":
        edit_roles(pet, lambda roles: set_member(roles["excludedFromClick"], name, not enabled))
    else:
        edit_roles(pet, lambda roles: set_member(alert_pool(roles, key), name, enabled))


def use_default_pool(pet, key):
    edit_roles(pet, lambda roles: roles["notificationsByActivity"].pop(key, None))


def is_audio(path):
    with open(path, "rb") as file:
        head = file.read(12)
    return (head[:4] in (b"OggS", b"fLaC", b"caff") or head[:3] == b"ID3" or head[4:8] == b"ftyp"
            or head[:4] == b"RIFF" and head[8:] == b"WAVE" or head[:4] == b"FORM" and head[8:11] == b"AIF"
            or head[:1] == b"\xff" and head[1:2] >= b"\xe0")


def add_sounds(pet, role, key, files):
    """Copies files next to the pet's other sounds; nothing is overwritten."""
    folder = sound_folder(pet)
    sources = [Path(file) for file in files]
    for source in sources:  # check everything before copying anything
        if source.suffix.lower() not in SOUND_EXTENSIONS or not is_audio(source):
            raise ValueError(f"not a supported audio file: {source.name}")
    load_roles(folder)
    folder.mkdir(parents=True, exist_ok=True)
    names = []
    for source in sources:
        target = folder / (f"sound-{source.name[1:]}" if source.name[0] == "." else source.name)
        if not (target.exists() and target.samefile(source)):
            if target.exists():
                target = folder / f"{target.stem}-{uuid.uuid4().hex[:8]}{target.suffix}"
            shutil.copyfile(source, target)
        names.append(target.name)

    def edit(roles):
        for name in names:
            set_member(roles["excludedFromClick"], name, role == "alert")
            if role == "alert":
                set_member(alert_pool(roles, key), name, True)
    edit_roles(pet, edit)


# --- Display capabilities ---------------------------------------------------

def wayland_globals():
    """Read registry globals in one round trip without requiring wayland-info."""
    display = os.environ.get("WAYLAND_DISPLAY") or "wayland-0"
    path = os.path.join(os.environ.get("XDG_RUNTIME_DIR", ""), display)
    with socket.socket(socket.AF_UNIX) as client:
        client.settimeout(1)
        client.connect(path)
        # wl_display.get_registry(new_id=2), wl_display.sync(callback=3).
        client.sendall(struct.pack("=6I", 1, 12 << 16 | 1, 2, 1, 12 << 16, 3))
        names = set()
        with client.makefile("rb") as stream:
            while True:
                header = stream.read(8)
                if len(header) != 8:
                    raise EOFError
                sender, word = struct.unpack("=II", header)
                size, opcode = word >> 16, word & 0xffff
                if size < 8 or size % 4:
                    raise ValueError("invalid Wayland message")
                payload = stream.read(size - 8)
                if len(payload) != size - 8:
                    raise EOFError
                if sender == 3:  # wl_callback.done
                    return names
                if sender == 2 and opcode == 0:  # wl_registry.global(name, interface, version)
                    names.add(payload[8:-4].split(b"\0", 1)[0].decode("ascii"))


def hypr_socket():
    signature = os.environ.get("HYPRLAND_INSTANCE_SIGNATURE")
    runtime = os.environ.get("XDG_RUNTIME_DIR")
    if not signature or not runtime:
        raise ValueError("Hyprland IPC is unavailable")
    return Path(runtime, "hypr", signature, ".socket.sock")


def display_mode():
    try:
        names = wayland_globals()
        if "zwlr_layer_shell_v1" in names:
            if (os.environ.get("HYPRLAND_INSTANCE_SIGNATURE")
                    and any(name.startswith("hyprland_") for name in names) and hypr_socket().is_socket()):
                return "hyprland"
            return "layer"
    except (OSError, ValueError, EOFError) as error:
        print(f"Display probe: {error}", file=sys.stderr)
    return "window"


# --- Hyprland cursor --------------------------------------------------------

def cursor():
    """Wayland hides the global pointer from clients; Hyprland's request socket reports it."""
    path = str(hypr_socket())
    previous = None
    changed = time.monotonic()
    parent = os.getppid()
    while os.getppid() == parent:
        with socket.socket(socket.AF_UNIX) as client:
            client.settimeout(1)
            client.connect(path)
            client.sendall(b"cursorpos")
            x, y = client.recv(64).decode().split(",")
        point = int(x), int(y)
        now = time.monotonic()
        if point != previous:
            previous = point
            changed = now
        # Keep shake detection's heartbeat below its 250 ms reset threshold.
        print(*point, flush=True)
        time.sleep(1 / 30 if now - changed < 0.6 else 0.125)


def main(arguments):
    match arguments:
        case ["watch"]:
            watch()
        case ["pets"]:
            print(json.dumps(pets()))
        case ["display"]:
            print(display_mode())
        case ["cursor"]:
            cursor()
        case ["hash", path]:
            print(sheet_hash(path))
        case ["sound-role", pet, name, ("click" | "alert") as role, ("0" | "1") as enabled, key]:
            set_sound_role(pet, name, role, enabled == "1", key)
        case ["default-pool", pet, key]:
            use_default_pool(pet, key)
        case ["add-sounds", pet, ("click" | "alert") as role, key, *files] if files:
            add_sounds(pet, role, key, files)
        case _:
            sys.exit("usage: backend.py watch | pets | display | cursor | hash FILE | sound-role PET FILE click|alert 0|1 KEY"
                     " | default-pool PET KEY | add-sounds PET click|alert KEY FILE...")


if __name__ == "__main__":
    try:
        main(sys.argv[1:])
    except (BrokenPipeError, KeyboardInterrupt):
        os._exit(0)
    except (OSError, ValueError) as error:
        sys.exit(str(error))
