using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32.SafeHandles;
using MultiCodexPets.Core;
using WinForms = System.Windows.Forms;

namespace MultiCodexPets;

/// <param name="WorkArea">Physical pixels.</param>
internal sealed record ScreenInfo(string Id, string Name, PetRect WorkArea, double Scale)
{
    /// <summary>The primary display comes first.</summary>
    public static List<ScreenInfo> All() => [.. WinForms.Screen.AllScreens.OrderByDescending(screen => screen.Primary).Select((screen, index) =>
    {
        var area = screen.WorkingArea;
        var monitor = Native.MonitorFromPoint(new() { X = screen.Bounds.X, Y = screen.Bounds.Y }, 2);
        var scale = Native.GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 ? dpi / 96.0 : 1;
        return new ScreenInfo(Native.MonitorId(screen.DeviceName),
            Loc.F("Display %d (%d × %d)", index + 1, screen.Bounds.Width, screen.Bounds.Height),
            new(area.X, area.Y, area.Width, area.Height), scale);
    })];

    public static ScreenInfo Containing(PetRect frame)
    {
        var screens = All();
        return screens.Find(screen => screen.WorkArea.Contains(frame.Center))
            ?? screens.Find(screen => screen.WorkArea.Intersects(frame)) ?? screens[0];
    }
}

internal static unsafe partial class Native
{
    [StructLayout(LayoutKind.Sequential)] public struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessEntry32
    {
        public uint Size, Usage, ProcessId;
        public nuint HeapId;
        public uint ModuleId, Threads, ParentProcessId;
        public int BasePriority;
        public uint Flags;
        public fixed char File[260];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplayDevice
    {
        public uint Size;
        public fixed char Name[32];
        public fixed char Description[128];
        public uint Flags;
        public fixed char Id[128];
        public fixed char Key[128];
    }

    [LibraryImport("user32")] private static partial int GetCursorPos(out Point point);
    [LibraryImport("user32")] private static partial int GetWindowRect(nint window, out Rect rect);
    [LibraryImport("user32")] private static partial int SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [LibraryImport("user32", EntryPoint = "GetWindowLongPtrW")] private static partial nint GetWindowLongPtr(nint window, int index);
    [LibraryImport("user32", EntryPoint = "SetWindowLongPtrW")] private static partial nint SetWindowLongPtr(nint window, int index, nint value);
    [LibraryImport("user32")] public static partial int SetForegroundWindow(nint window);
    [LibraryImport("user32")] public static partial nint MonitorFromPoint(Point point, uint flags);
    [LibraryImport("shcore")] public static partial int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
    [LibraryImport("user32", EntryPoint = "EnumDisplayDevicesW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int EnumDisplayDevices(string device, uint index, DisplayDevice* result, uint flags);
    [LibraryImport("kernel32", SetLastError = true)] private static partial nint CreateToolhelp32Snapshot(uint flags, uint process);
    [LibraryImport("kernel32", EntryPoint = "Process32FirstW")] private static partial int Process32First(nint snapshot, ProcessEntry32* entry);
    [LibraryImport("kernel32", EntryPoint = "Process32NextW")] private static partial int Process32Next(nint snapshot, ProcessEntry32* entry);
    [LibraryImport("kernel32")] private static partial nint OpenProcess(uint access, int inherit, uint process);
    [LibraryImport("kernel32", EntryPoint = "QueryFullProcessImageNameW")]
    private static partial int QueryFullProcessImageName(nint process, uint flags, char* name, ref uint size);
    [LibraryImport("kernel32")] private static partial int CloseHandle(nint handle);
    [LibraryImport("kernel32", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [LibraryImport("ntdll")]
    private static partial int NtQueryInformationFile(SafeFileHandle file, nint* status, nuint* buffer, uint length, int type);

    public static PetPoint Cursor() => GetCursorPos(out var point) != 0 ? new(point.X, point.Y) : new(double.NaN, double.NaN);

    public static PetPoint WindowOrigin(nint window) => GetWindowRect(window, out var rect) != 0 ? new(rect.Left, rect.Top) : default;

    /// <summary>Moves without resizing, activating, or changing Z order.</summary>
    public static void Move(nint window, PetPoint origin) =>
        SetWindowPos(window, 0, (int)Math.Round(origin.X), (int)Math.Round(origin.Y), 0, 0, 0x0001 | 0x0004 | 0x0010);

    /// <summary>Hides the window from the taskbar and Alt+Tab, and keeps the current app focused.</summary>
    public static nint MakeOverlay(Window window, bool clickThrough)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();
        const nint noActivate = 0x08000000, toolWindow = 0x80, transparent = 0x20;
        SetWindowLongPtr(handle, -20, GetWindowLongPtr(handle, -20) | noActivate | toolWindow | (clickThrough ? transparent : 0));
        return handle;
    }

    /// <summary>The monitor's own ID; "\\.\DISPLAY1" can change between restarts.</summary>
    public static string MonitorId(string deviceName)
    {
        var device = new DisplayDevice { Size = (uint)sizeof(DisplayDevice) };
        return EnumDisplayDevices(deviceName, 0, &device, 1) != 0 && new string(device.Id) is { Length: > 0 } id ? id : deviceName;
    }

    public static List<ProcessEntry>? Processes()
    {
        var snapshot = CreateToolhelp32Snapshot(2, 0);
        if (snapshot == -1) return null;
        try
        {
            List<ProcessEntry> processes = [];
            var entry = new ProcessEntry32 { Size = (uint)sizeof(ProcessEntry32) };
            for (var found = Process32First(snapshot, &entry); found != 0; found = Process32Next(snapshot, &entry))
                processes.Add(new((int)entry.ProcessId, (int)entry.ParentProcessId, ImagePath(entry.ProcessId) ?? new string(entry.File)));
            return processes;
        }
        finally { CloseHandle(snapshot); }
    }

    private static string? ImagePath(uint pid)
    {
        var process = OpenProcess(0x1000, 0, pid);
        if (process == 0) return null;
        var buffer = stackalloc char[1024];
        uint size = 1024;
        var succeeded = QueryFullProcessImageName(process, 0, buffer, ref size) != 0;
        CloseHandle(process);
        return succeeded ? new string(buffer, 0, (int)size) : null;
    }

    /// <summary>Lists the processes that have a file open. Asks only for attributes, so it never blocks the writer.</summary>
    public static int[] ProcessesUsing(string path)
    {
        using var file = CreateFile(path, 0x80, 7, 0, 3, 0, 0);
        if (file.IsInvalid) return [];
        const int capacity = 64, fileProcessIdsUsingFile = 47;
        var status = stackalloc nint[2];
        var buffer = stackalloc nuint[capacity];
        if (NtQueryInformationFile(file, status, buffer, (uint)(capacity * sizeof(nuint)), fileProcessIdsUsingFile) < 0) return [];
        var result = new int[Math.Min(*(uint*)buffer, capacity - 1)];
        for (var index = 0; index < result.Length; index++) result[index] = (int)buffer[index + 1];
        return result;
    }
}
