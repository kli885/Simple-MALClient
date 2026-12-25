using SimpleMALClient.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace SimpleMALClient.Controls;

/// <summary>Goes on top of a card, and draws a border around it while its title is open in the details panel.</summary>
public sealed partial class OpenBorder : UserControl
{
    public static readonly DependencyProperty ItemProperty =
        DependencyProperty.Register(nameof(Item), typeof(MediaItem), typeof(OpenBorder), new PropertyMetadata(null));

    public MediaItem? Item
    {
        get => (MediaItem?)GetValue(ItemProperty);
        set => SetValue(ItemProperty, value);
    }

    public OpenBorder()
    {
        InitializeComponent();
    }
}
