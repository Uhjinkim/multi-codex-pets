"""Exercise the tray on a private bus, without touching the user's running pets."""
import importlib.util
import json
import select
import shutil
import subprocess
import sys
import time
import unittest
from pathlib import Path


class TrayTests(unittest.TestCase):
    @unittest.skipUnless(shutil.which("dbus-run-session") and importlib.util.find_spec("gi"),
                         "needs D-Bus and PyGObject")
    def test_tray_menu(self):
        import gi
        try:
            gi.require_version("Dbusmenu", "0.4")
        except ValueError:
            self.skipTest("needs libdbusmenu-glib")
        subprocess.run(["dbus-run-session", "--", sys.executable, __file__, "--private"],
                       check=True, timeout=10)


def check_menu():
    from gi.repository import Gio, GLib

    bus = Gio.bus_get_sync(Gio.BusType.SESSION)
    tray = subprocess.Popen([sys.executable, str(Path(__file__).with_name("tray.py"))],
                            stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True)
    try:
        print(json.dumps({"toggle": ["Hide Pets"], "mode": ["Mode"], "walking": ["Walk", True]}),
              file=tray.stdin, flush=True)
        for _ in range(80):
            names = bus.call_sync("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus",
                                  "ListNames", None, None, Gio.DBusCallFlags.NONE, 1000, None).unpack()[0]
            peer = next((name for name in names if name.startswith(":") and name != bus.get_unique_name()), None)
            if peer:
                try:
                    props = bus.call_sync(peer, "/StatusNotifierItem", "org.freedesktop.DBus.Properties",
                                          "GetAll", GLib.Variant("(s)", ("org.kde.StatusNotifierItem",)),
                                          None, Gio.DBusCallFlags.NONE, 1000, None).unpack()[0]
                    break
                except GLib.Error:
                    pass
            time.sleep(0.025)
        else:
            raise AssertionError("Tray did not register")
        assert props["ItemIsMenu"] and props["Id"] == "multi-codex-pets"

        def call(method, params):
            return bus.call_sync(peer, props["Menu"], "com.canonical.dbusmenu", method, params,
                                 None, Gio.DBusCallFlags.NONE, 1000, None).unpack()

        for _ in range(10):
            _, layout = call("GetLayout", GLib.Variant("(iias)", (0, -1, [])))
        rows = layout[2]
        assert rows[0][1]["label"] == "Hide Pets"
        walk = rows[2][2][1]
        assert walk[1]["toggle-state"] == 1
        call("Event", GLib.Variant("(isvu)", (walk[0], "clicked", GLib.Variant("i", 0), 0)))
        assert select.select([tray.stdout], [], [], 2)[0]
        assert tray.stdout.readline().strip() == "walking"
    finally:
        tray.communicate(timeout=2)
    assert tray.returncode == 0


if __name__ == "__main__":
    if "--private" in sys.argv:
        check_menu()
    else:
        unittest.main()
