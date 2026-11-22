using Microsoft.UI.Xaml;

namespace MalClient.Controls;

/// <summary>Small helpers callable from x:Bind.</summary>
public static class Ui
{
    public static Visibility VisibleIf(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility VisibleIfText(string? value) =>
        string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
}
