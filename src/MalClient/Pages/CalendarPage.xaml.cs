using System.Globalization;
using MalClient.Core;
using MalClient.Services;
using MalClient.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;

namespace MalClient.Pages;

public sealed partial class CalendarPage : Page
{
    public CalendarPage()
    {
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        LoadingRing.IsActive = true;
        try
        {
            await AppServices.Store.LoadMyListAsync(MediaKind.Anime, force: false);
            Build();
        }
        catch (Exception ex)
        {
            MainWindow.Instance.HandleError(ex, "Couldn't load your anime list");
        }
        finally
        {
            LoadingRing.IsActive = false;
        }
    }

    private void Build()
    {
        var airing = AppServices.Store.ListItems(MediaKind.Anime)
            .Where(i => i.MyStatus == Statuses.Watching && i.AiringStatus == "currently_airing")
            .Select(i => (Item: i, Slot: Formatting.BroadcastLocal(i.Broadcast)))
            .Where(x => x.Slot is not null)
            .ToList();

        DaysGrid.Children.Clear();
        DaysGrid.ColumnDefinitions.Clear();

        if (airing.Count == 0)
        {
            EmptyText.Text = "None of the anime you're watching are currently airing.";
            EmptyText.Visibility = Visibility.Visible;
            return;
        }
        EmptyText.Visibility = Visibility.Collapsed;

        // Start the week on today.
        var today = DateTime.Now.DayOfWeek;
        for (var offset = 0; offset < 7; offset++)
        {
            var day = (DayOfWeek)(((int)today + offset) % 7);
            DaysGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 170 });

            var column = new StackPanel { Spacing = 8 };
            column.Children.Add(new TextBlock
            {
                Text = offset == 0 ? "Today" : CultureInfo.CurrentCulture.DateTimeFormat.GetDayName(day),
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                FontSize = 16,
                Margin = new Thickness(4, 0, 0, 4),
                Foreground = offset == 0 ? (Brush)Application.Current.Resources["AccentTextFillColorPrimaryBrush"] : null,
            });

            foreach (var (item, slot) in airing.Where(x => x.Slot!.Value.Day == day).OrderBy(x => x.Slot!.Value.Time))
                column.Children.Add(Entry(item, slot!.Value.Time));

            Grid.SetColumn(column, offset);
            DaysGrid.Children.Add(column);
        }
    }

    private static UIElement Entry(MediaItem item, TimeOnly? time)
    {
        var card = new Grid
        {
            ColumnSpacing = 8,
            Padding = new Thickness(6),
            CornerRadius = new CornerRadius(6),
            Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
        };
        card.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        card.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        card.Children.Add(new Image
        {
            Height = 80,
            Stretch = Stretch.UniformToFill,
            Source = item.ImageUri is null ? null : new BitmapImage(item.ImageUri) { DecodePixelWidth = 56 },
        });

        var text = new StackPanel { Spacing = 2 };
        text.Children.Add(new TextBlock { Text = item.Title, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock
        {
            Text = time?.ToString("t", CultureInfo.CurrentCulture) ?? "Time unknown",
            FontSize = 12,
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
        });
        text.Children.Add(new TextBlock
        {
            Text = $"Watched {item.ProgressText}",
            FontSize = 12,
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
        });
        Grid.SetColumn(text, 1);
        card.Children.Add(text);

        var button = new Button
        {
            Content = card,
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
        };
        button.Click += (_, _) => MainWindow.Instance.ShowDetails(item);
        return button;
    }
}
