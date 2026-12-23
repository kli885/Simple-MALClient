using SimpleMALClient.Core;
using SimpleMALClient.Services;
using SimpleMALClient.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace SimpleMALClient.Controls;

/// <summary>A poster card for one anime or manga, used in every grid.</summary>
public sealed partial class MediaCard : UserControl
{
    public static readonly DependencyProperty ItemProperty =
        DependencyProperty.Register(nameof(Item), typeof(MediaItem), typeof(MediaCard), new PropertyMetadata(null));

    public MediaItem? Item
    {
        get => (MediaItem?)GetValue(ItemProperty);
        set => SetValue(ItemProperty, value);
    }

    public MediaCard()
    {
        InitializeComponent();
    }

    private void QuickMenu_Opening(object sender, object e)
    {
        QuickMenu.Items.Clear();
        if (Item is not { } item) return;

        if (item.IsOnList && (item.TotalUnits == 0 || item.MyUnits < item.TotalUnits))
        {
            var plusOne = new MenuFlyoutItem
            {
                Text = $"+1 {item.UnitName} ({item.MyUnits + 1}/{item.TotalUnitsText})",
                Icon = new SymbolIcon(Symbol.Add),
            };
            plusOne.Click += async (_, _) => await MediaActions.IncrementAsync(item);
            QuickMenu.Items.Add(plusOne);
        }

        var statusMenu = new MenuFlyoutSubItem { Text = item.IsOnList ? "Set status" : "Add to list" };
        foreach (var status in Statuses.For(item.Kind))
        {
            var option = new ToggleMenuFlyoutItem { Text = Statuses.Display(status), IsChecked = item.MyStatus == status };
            option.Click += async (_, _) => await MediaActions.SetStatusAsync(item, status);
            statusMenu.Items.Add(option);
        }
        QuickMenu.Items.Add(statusMenu);

        QuickMenu.Items.Add(new MenuFlyoutSeparator());

        var details = new MenuFlyoutItem { Text = "Details", Icon = new SymbolIcon(Symbol.More) };
        details.Click += (_, _) => MainWindow.Instance.ShowDetails(item);
        QuickMenu.Items.Add(details);

        var open = new MenuFlyoutItem { Text = "View on MyAnimeList", Icon = new SymbolIcon(Symbol.Globe) };
        open.Click += (_, _) => MediaActions.OpenOnMal(item);
        QuickMenu.Items.Add(open);
    }
}
