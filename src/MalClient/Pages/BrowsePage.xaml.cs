using MalClient.Controls;
using MalClient.Core;
using MalClient.Core.Models;
using MalClient.Services;
using MalClient.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace MalClient.Pages;

public enum BrowseKind { Search, Seasonal, Ranking, Suggestions }

public sealed record BrowseRequest(BrowseKind Kind, string? RankingType = null);

/// <summary>Any grid of anime that isn't the user's own list: search, seasonal, top, recommendations.</summary>
public sealed partial class BrowsePage : Page
{
    private static readonly string[] Seasons = ["winter", "spring", "summer", "fall"];

    private BrowseRequest _request = new(BrowseKind.Search);
    private CancellationTokenSource? _loadCts;
    private string _query = "";
    private int _year;
    private int _seasonIndex;

    public BrowsePage()
    {
        InitializeComponent();
        var now = DateTime.Now;
        _year = now.Year;
        _seasonIndex = (now.Month - 1) / 3;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _request = e.Parameter as BrowseRequest ?? new BrowseRequest(BrowseKind.Search);

        HeaderText.Text = _request.Kind switch
        {
            BrowseKind.Search => "Search",
            BrowseKind.Seasonal => "Seasonal Anime",
            BrowseKind.Suggestions => "Recommendations for you",
            _ => RankingTitle(_request.RankingType),
        };
        SearchBox.Visibility = Ui.VisibleIf(_request.Kind == BrowseKind.Search);
        SeasonPicker.Visibility = Ui.VisibleIf(_request.Kind == BrowseKind.Seasonal);

        if (_request.Kind == BrowseKind.Search)
        {
            ShowMessage("Type a title and press Enter.");
            SearchBox.Focus(FocusState.Programmatic);
        }
        else
        {
            _ = LoadAsync();
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _loadCts?.Cancel();
    }

    private static string RankingTitle(string? type) => type switch
    {
        "airing" => "Top Airing",
        "upcoming" => "Top Upcoming",
        "tv" => "Top TV Series",
        "movie" => "Top Movies",
        "ova" => "Top OVAs",
        "special" => "Top Specials",
        "bypopularity" => "Most Popular",
        "favorite" => "Most Favourited",
        _ => "Top Anime",
    };

    private async Task LoadAsync()
    {
        _loadCts?.Cancel();
        var cts = _loadCts = new CancellationTokenSource();

        AnimeGrid.ItemsSource = null;
        EmptyText.Visibility = Visibility.Collapsed;
        LoadingRing.IsActive = true;
        SeasonText.Text = $"{Formatting.Humanize(Seasons[_seasonIndex])} {_year}";
        try
        {
            var api = AppServices.RequireApi();
            List<AnimeEntry> entries = _request.Kind switch
            {
                BrowseKind.Search => await api.SearchAnimeAsync(_query, cts.Token),
                BrowseKind.Seasonal => await api.GetSeasonalAnimeAsync(_year, Seasons[_seasonIndex], cts.Token),
                BrowseKind.Suggestions => await api.GetSuggestionsAsync(cts.Token),
                _ => await api.GetRankingAsync(_request.RankingType ?? "all", cts.Token),
            };
            if (cts.IsCancellationRequested) return;

            var items = AppServices.Store.UpsertAll(entries);
            AnimeGrid.ItemsSource = items;
            if (items.Count == 0)
                ShowMessage(_request.Kind == BrowseKind.Suggestions
                    ? "MyAnimeList has no suggestions for you yet. Rate a few more anime and check back."
                    : "Nothing found.");
        }
        catch (Exception e) when (!cts.IsCancellationRequested)
        {
            ShowMessage($"Couldn't load this page.\n{e.Message}");
            MainWindow.Instance.HandleError(e, "Couldn't load anime");
        }
        catch (Exception)
        {
            // Replaced by a newer load.
        }
        finally
        {
            if (_loadCts == cts) LoadingRing.IsActive = false;
        }
    }

    private void ShowMessage(string text)
    {
        EmptyText.Text = text;
        EmptyText.Visibility = Visibility.Visible;
    }

    private async void SearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var query = args.QueryText.Trim();
        if (query.Length < 3)
        {
            AnimeGrid.ItemsSource = null;
            ShowMessage("MyAnimeList needs at least 3 letters to search.");
            return;
        }
        _query = query;
        HeaderText.Text = "Search";
        await LoadAsync();
    }

    private async void PreviousSeason_Click(object sender, RoutedEventArgs e)
    {
        if (--_seasonIndex < 0) { _seasonIndex = 3; _year--; }
        await LoadAsync();
    }

    private async void NextSeason_Click(object sender, RoutedEventArgs e)
    {
        if (++_seasonIndex > 3) { _seasonIndex = 0; _year++; }
        await LoadAsync();
    }

    private void AnimeGrid_ItemClick(object sender, ItemClickEventArgs e) =>
        MainWindow.Instance.ShowDetails((AnimeItem)e.ClickedItem);
}
