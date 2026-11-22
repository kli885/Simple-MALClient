using MalClient.Core;
using MalClient.Services;
using MalClient.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MalClient.Controls;

public sealed partial class AnimeCard : UserControl
{
    public static readonly DependencyProperty ItemProperty =
        DependencyProperty.Register(nameof(Item), typeof(AnimeItem), typeof(AnimeCard), new PropertyMetadata(null));

    public AnimeItem? Item
    {
        get => (AnimeItem?)GetValue(ItemProperty);
        set => SetValue(ItemProperty, value);
    }

    public AnimeCard()
    {
        InitializeComponent();
    }

    private void QuickMenu_Opening(object sender, object e)
    {
        QuickMenu.Items.Clear();
        if (Item is not { } item) return;

        if (item.IsOnList && (item.NumEpisodes == 0 || item.MyEpisodes < item.NumEpisodes))
        {
            var plusOne = new MenuFlyoutItem
            {
                Text = $"+1 episode ({item.MyEpisodes + 1}/{item.EpisodesTotalText})",
                Icon = new SymbolIcon(Symbol.Add),
            };
            plusOne.Click += async (_, _) => await AnimeActions.IncrementEpisodeAsync(item);
            QuickMenu.Items.Add(plusOne);
        }

        var statusMenu = new MenuFlyoutSubItem { Text = item.IsOnList ? "Set status" : "Add to list" };
        foreach (var status in Statuses.All)
        {
            var option = new ToggleMenuFlyoutItem { Text = Statuses.Display(status), IsChecked = item.MyStatus == status };
            option.Click += async (_, _) => await AnimeActions.SetStatusAsync(item, status);
            statusMenu.Items.Add(option);
        }
        QuickMenu.Items.Add(statusMenu);

        QuickMenu.Items.Add(new MenuFlyoutSeparator());

        var details = new MenuFlyoutItem { Text = "Details", Icon = new SymbolIcon(Symbol.More) };
        details.Click += (_, _) => MainWindow.Instance.ShowDetails(item);
        QuickMenu.Items.Add(details);

        var open = new MenuFlyoutItem { Text = "View on MyAnimeList", Icon = new SymbolIcon(Symbol.Globe) };
        open.Click += (_, _) => AnimeActions.OpenOnMal(item);
        QuickMenu.Items.Add(open);
    }
}
