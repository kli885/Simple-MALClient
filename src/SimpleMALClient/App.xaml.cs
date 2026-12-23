using SimpleMALClient.Services;
using Microsoft.UI.Xaml;

namespace SimpleMALClient;

public partial class App : Application
{
    private Window? _window;

    public App()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => CrashLog.Write(e.ExceptionObject as Exception);
        QuietWaitContext.Install();
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            CrashLog.Write(e.Exception);
            // Once the window is up, show the problem instead of crashing.
            if (MainWindow.Instance is { } window)
            {
                e.Handled = true;
                window.HandleError(e.Exception);
            }
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            AppServices.Initialize();
            _window = new MainWindow();
            _window.Activate();
        }
        catch (Exception e)
        {
            CrashLog.Write(e);
            throw;
        }
    }
}
