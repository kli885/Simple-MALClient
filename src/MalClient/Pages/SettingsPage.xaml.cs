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
    }

    private void SignOut_Click(object sender, RoutedEventArgs e) => MainWindow.Instance.SignOut();
}
