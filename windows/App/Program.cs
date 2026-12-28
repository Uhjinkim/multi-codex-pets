using System.Windows;
using System.Windows.Forms.Integration;
using WinForms = System.Windows.Forms;

namespace MultiCodexPets;

internal static class Program
{
    [STAThread]
    private static void Main(string[] arguments)
    {
        using var openSettings = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\MultiCodexPets.OpenSettings", out var first);
        if (!first)
        {
            // Launching the running app again opens its settings.
            openSettings.Set();
            return;
        }
        WinForms.Application.EnableVisualStyles();
        WinForms.Application.SetColorMode(WinForms.SystemColorMode.System);
        // Lets the tray and pet menus receive keyboard and dismissal messages from the WPF loop.
        WindowsFormsHost.EnableWindowsFormsInterop();
        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        using var controller = new AppController();
        var registration = ThreadPool.RegisterWaitForSingleObject(openSettings,
            (_, _) => application.Dispatcher.BeginInvoke(() => controller.OpenSettings()), null, Timeout.Infinite, false);
        application.Startup += (_, _) => controller.Start(arguments.Contains("--settings"));
        application.Run();
        registration.Unregister(null);
    }
}
