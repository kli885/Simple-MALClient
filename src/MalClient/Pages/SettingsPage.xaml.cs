using System.Reflection;
using MalClient.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MalClient.Pages;

public sealed partial class SettingsPage : Page
{
    public SettingsPage()
    {
        InitializeComponent();
        AccountText.Text = AppServices.UserName is { } name ? $"Signed in as {name}" : "Signed in";
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = $"MAL Client {version?.ToString(3)}";
        AdultSwitch.IsOn = AppSettings.Current.ShowAdultContent;
    }

    private void AdultSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        var show = AdultSwitch.IsOn;
        if (show == AppSettings.Current.ShowAdultContent) return; // the initial IsOn above
        AppSettings.Current.ShowAdultContent = show;
        // Turning adult content on also switches on the calendar's "Show 18+" chip, so it takes effect there
        // straight away. The chip can still be turned off on its own afterwards.
        if (show) AppSettings.Current.CalendarShowAdult = true;
        AppSettings.Current.Save();
        if (AppServices.Api is { } api) api.IncludeAdult = show;
        // Pages reload their lists when you go back to them; the calendar's list is cached, so drop it.
        AppServices.Store.ForgetAllAiring();
    }

    private void SignOut_Click(object sender, RoutedEventArgs e) => MainWindow.Instance.SignOut();
}
