using System.Reflection;
using SimpleMALClient.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace SimpleMALClient.Pages;

public sealed partial class SettingsPage : Page
{
    public SettingsPage()
    {
        InitializeComponent();
        AccountText.Text = AppServices.UserName is { } name ? $"Signed in as {name}" : "Signed in";
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = $"Simple MALClient {version?.ToString(3)}";
        AdultSwitch.IsOn = AppSettings.Current.ShowAdultContent;
        _ = ShowCacheSizeAsync();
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
        // Saved browse pages and the calendar's list were made with the old setting, so drop them.
        _ = AppServices.Cache.ClearAsync(BrowsePage.BrowseCacheFolder);
        AppServices.Store.ForgetAllAiring();
        _ = ShowCacheSizeAsync();
    }

    private async Task ShowCacheSizeAsync()
    {
        var megabytes = (await AppServices.Cache.GetSizeAsync() + await AppServices.Posters.GetSizeAsync()) / 1_000_000.0;
        CacheSizeText.Text = megabytes < 0.1 ? "Using less than 0.1 MB." : $"Using {megabytes:0.0} MB.";
    }

    private async void ClearCache_Click(object sender, RoutedEventArgs e)
    {
        AppServices.ListPosters.Stop();
        var cleared = await AppServices.Cache.ClearAsync() & await AppServices.Posters.ClearAsync();
        await ShowCacheSizeAsync();
        if (!cleared) CacheSizeText.Text += " Some files were in use; try again.";
    }

    private async void Kofi_Click(object sender, RoutedEventArgs e) =>
        await Windows.System.Launcher.LaunchUriAsync(new Uri("https://ko-fi.com/plutomonkey"));

    private void SignOut_Click(object sender, RoutedEventArgs e) => MainWindow.Instance.SignOut();
}
