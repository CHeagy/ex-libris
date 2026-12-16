using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace ExLibris.App;

public static class Program
{
    [STAThread]
    private static int Main()
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        var args = Environment.GetCommandLineArgs();
        // A shortcut link can come from anywhere, so its command line never carries the uninstaller's switches.
        var fromLink = ExLibris.Core.Storage.LaunchAction.HasLink(args);
        // The uninstaller's tidying up: forget the notification registration, then stop.
        if (args.Contains("--unregister") && !fromLink)
        {
            Services.Notifications.Unregister();
            return 0;
        }
        if (HandedToRunningCopy()) return 0;
        if (args.Contains("--quit") && !fromLink) return 0;   // nothing running to quit
        Application.Start(start =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App();
        });
        return 0;
    }

    private static bool HandedToRunningCopy()
    {
        var folder = AppContext.BaseDirectory.TrimEnd('\\').ToLowerInvariant();
        var key = "ExLibris-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder)))[..16];
        AppInstance running;
        try
        {
            running = AppInstance.FindOrRegisterForKey(key);
        }
        catch (Exception)
        {
            return false;
        }
        if (running.IsCurrent)
        {
            running.Activated += (_, e) =>
            {
                if (e.Kind == ExtendedActivationKind.AppNotification) App.OpenedFromNotification(e);
                else App.OpenedAgain((e.Data as Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs)?.Arguments);
            };
            return false;
        }
        AllowSetForegroundWindow(running.ProcessId);
        var args = AppInstance.GetCurrent().GetActivatedEventArgs();
        Task.Run(() => running.RedirectActivationToAsync(args).AsTask().Wait()).Wait(TimeSpan.FromSeconds(10));
        return true;
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint processId);
}
