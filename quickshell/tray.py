"""Export a menu-only StatusNotifierItem. Quickshell owns the state and actions."""
import json
import sys
from pathlib import Path

import gi

gi.require_version("Dbusmenu", "0.4")
from gi.repository import Dbusmenu, Gio, GLib

APP_ID = "multi-codex-pets"
TITLE = "Multi Codex Pets"
WATCHER = "org.kde.StatusNotifierWatcher"
PROPERTIES = {
    "Id": ("s", APP_ID),
    "Title": ("s", TITLE),
    "Status": ("s", "Active"),
    "Category": ("s", "ApplicationStatus"),
    "IconName": ("s", APP_ID + "-symbolic"),
    "IconThemePath": ("s", str(Path(__file__).resolve().parent)),
    "ItemIsMenu": ("b", True),
    "Menu": ("o", "/MenuBar"),
    "ToolTip": ("(sa(iiay)ss)", ("", [], TITLE, "")),
}


def register(bus, name, owner):
    bus.call(name, "/StatusNotifierWatcher", WATCHER, "RegisterStatusNotifierItem",
             GLib.Variant("(s)", ("/StatusNotifierItem",)), None, Gio.DBusCallFlags.NONE, 5000)


def main():
    bus = Gio.bus_get_sync(Gio.BusType.SESSION)
    props = "".join(f'<property name="{key}" type="{kind}" access="read"/>'
                    for key, (kind, _) in PROPERTIES.items())
    xml = f'<node><interface name="org.kde.StatusNotifierItem">{props}</interface></node>'
    interface = Gio.DBusNodeInfo.new_for_xml(xml).interfaces[0]
    bus.register_object("/StatusNotifierItem", interface, None,
                        lambda *args: GLib.Variant(*PROPERTIES[args[-1]]), None)

    server = Dbusmenu.Server.new("/MenuBar")
    root = Dbusmenu.Menuitem.new()
    items = {}

    def add(parent, action, toggle=None):
        item = Dbusmenu.Menuitem.new()
        if action is None:
            item.property_set("type", "separator")
        else:
            items[action] = item
            if toggle:
                item.property_set("toggle-type", toggle)
            if action != "mode":
                item.connect("item-activated", lambda *_: print(action, flush=True))
        parent.child_append(item)
        return item

    add(root, "toggle")
    add(root, "alerts", "checkmark")
    modes = add(root, "mode")
    modes.property_set("children-display", "submenu")
    for key in ("sessions", "walking", "manual"):
        add(modes, key, "radio")
    add(root, None)
    add(root, "settings")
    add(root, None)
    add(root, "quit")
    server.set_root(root)
    loop = GLib.MainLoop()

    def update(stream, condition):
        line = stream.readline()
        if not line:
            loop.quit()
            return False
        for key, values in json.loads(line).items():
            items[key].property_set("label", values[0])
            if len(values) > 1:
                items[key].property_set_int("toggle-state", int(values[1]))
        return True

    # Watch the same buffer we read, including multiple updates in one pipe write.
    channel = GLib.IOChannel.unix_new(sys.stdin.fileno())
    GLib.io_add_watch(channel, GLib.PRIORITY_DEFAULT, GLib.IO_IN | GLib.IO_HUP, update)
    Gio.bus_watch_name_on_connection(bus, WATCHER, Gio.BusNameWatcherFlags.NONE, register, None)
    loop.run()


if __name__ == "__main__":
    main()
