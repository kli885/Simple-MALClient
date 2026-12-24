using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using SimpleMALClient.Services;
using Velopack;

namespace SimpleMALClient;

/// <summary>Where the app starts. Replaces the Main that WinUI normally generates, because Velopack must go first.</summary>
public static class Program
{
    [STAThread]
    private static void Main()
    {
        // The installer runs the app for a moment while it installs, updates or uninstalls; this handles that and
        // exits. It also installs an update that was downloaded last time. Otherwise it does nothing.
        VelopackApp.Build().Run();

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(p =>
        {
            SynchronizationContext.SetSynchronizationContext(
                new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            new App();
        });
    }
}
