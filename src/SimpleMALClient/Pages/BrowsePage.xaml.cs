using System.Collections.ObjectModel;
using SimpleMALClient.Controls;
using SimpleMALClient.Core;
using SimpleMALClient.Core.Models;
using SimpleMALClient.Services;
using SimpleMALClient.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace SimpleMALClient.Pages;

public enum BrowseKind { Search, Seasonal, Ranking, Suggestions }

public sealed record BrowseRequest(BrowseKind Kind);

/// <summary>Any grid of anime that isn't the user's own list: search, seasonal, top, recommendations.</summary>
public sealed partial class BrowsePage : Page, IRefreshable
{
    private static readonly string[] Seasons = ["winter", "spring", "summer", "fall"];

    // Remembered while the app is open, so going back to Top Anime reopens the same category.
    private static string _rankingType = "all";

    private BrowseRequest _request = new(BrowseKind.Search);
    private bool _selectingTab;
    private CancellationTokenSource? _loadCts;
    private string _query = "";
    private DateTime? _updatedAt; // when what's showing was downloaded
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
            _ => "Top Anime",
        };
        SearchBox.Visibility = Ui.VisibleIf(_request.Kind == BrowseKind.Search);
        SeasonPicker.Visibility = Ui.VisibleIf(_request.Kind == BrowseKind.Seasonal);
        RankingTabsScroller.Visibility = Ui.VisibleIf(_request.Kind == BrowseKind.Ranking);

        if (_request.Kind == BrowseKind.Ranking)
        {
            // Highlight the remembered category without triggering a second load.
            _selectingTab = true;
            RankingTabs.SelectedItem = RankingTabs.Items.FirstOrDefault(i => (string)i.Tag == _rankingType)
                                       ?? RankingTabs.Items[0];
            _selectingTab = false;
        }

        if (_request.Kind == BrowseKind.Search)
        {
            RefreshButton.IsEnabled = false; // nothing to refresh until you search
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

    private async void RankingTabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_selectingTab || _request.Kind != BrowseKind.Ranking) return;
        if (sender.SelectedItem?.Tag is not string type || type == _rankingType) return;
        _rankingType = type;
        await LoadAsync();
    }

    /// <summary>Where this page's saved copy lives, or null for search, which isn't saved.</summary>
    private string? CacheKey => _request.Kind switch
    {
        BrowseKind.Seasonal => $"{BrowseCacheFolder}/season-{_year}-{Seasons[_seasonIndex]}",
        BrowseKind.Ranking => $"{BrowseCacheFolder}/top-{_rankingType}",
        BrowseKind.Suggestions => $"{BrowseCacheFolder}/suggestions",
        _ => null,
    };

    public const string BrowseCacheFolder = "browse";

    /// <summary>How old a saved copy can be before it's downloaded again. Past seasons hardly change.</summary>
    private TimeSpan CacheAge
    {
        get
        {
            var now = DateTime.Now;
            var isPastSeason = _request.Kind == BrowseKind.Seasonal &&
                               (_year, _seasonIndex).CompareTo((now.Year, (now.Month - 1) / 3)) < 0;
            return isPastSeason ? TimeSpan.FromDays(7) : TimeSpan.FromHours(3);
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    public Task RefreshAsync() =>
        _request.Kind == BrowseKind.Search && _query.Length == 0 ? Task.CompletedTask : LoadAsync(refresh: true);

    /// <param name="refresh">Download the page that's showing again, leaving it up meanwhile.</param>
    private async Task LoadAsync(bool refresh = false)
    {
        _loadCts?.Cancel();
        var cts = _loadCts = new CancellationTokenSource();

        var shown = refresh ? AnimeGrid.ItemsSource as ObservableCollection<MediaItem> : null;
        if (shown is null)
        {
            AnimeGrid.ItemsSource = null;
            _updatedAt = null;
        }
        UpdateAge();
        EmptyText.Visibility = Visibility.Collapsed;
        LoadingRing.IsActive = refresh;
        RefreshButton.IsEnabled = false;
        SeasonText.Text = $"{Formatting.Humanize(Seasons[_seasonIndex])} {_year}";
        try
        {
            // Show the saved copy straight away. If it's recent, that's all; otherwise refresh it.
            var cacheKey = CacheKey;
            if (cacheKey is not null && !refresh && await AppServices.Cache.ReadAsync<List<AnimeEntry>>(cacheKey) is { } saved)
            {
                if (cts.IsCancellationRequested) return;
                AnimeGrid.ItemsSource = shown = new(AppServices.Store.FromSavedPage(saved.Data));
                _updatedAt = saved.SavedAt.ToLocalTime();
                if (saved.IsYoungerThan(CacheAge)) return;
            }
            if (cts.IsCancellationRequested) return;
            LoadingRing.IsActive = refresh || shown is null;

            var api = AppServices.RequireApi();
            var stamp = AppServices.Store.EditStamp;
            var generation = AppServices.Cache.Generation;
            List<AnimeEntry> entries = _request.Kind switch
            {
                BrowseKind.Search => await api.SearchAnimeAsync(_query, cts.Token),
                BrowseKind.Seasonal => await api.GetSeasonalAnimeAsync(_year, Seasons[_seasonIndex], cts.Token),
                BrowseKind.Suggestions => await api.GetSuggestionsAsync(cts.Token),
                _ => await api.GetRankingAsync(_rankingType, cts.Token),
            };
            if (cts.IsCancellationRequested) return;

            _updatedAt = DateTime.Now;
            if (cacheKey is not null && entries.Count > 0)
                _ = AppServices.Cache.Write(cacheKey, entries, generation);
            var items = AppServices.Store.UpsertAll(entries, stamp);
            if (shown is null || !ListSync.TryUpdate(shown, items))
                AnimeGrid.ItemsSource = new ObservableCollection<MediaItem>(items);
            if (items.Count == 0)
                ShowMessage(_request.Kind == BrowseKind.Suggestions
                    ? "MyAnimeList has no suggestions for you yet. Rate a few more anime and check back."
                    : "Nothing found.");
        }
        catch (Exception e) when (!cts.IsCancellationRequested)
        {
            if (shown is null) ShowMessage($"Couldn't load this page.\n{e.Message}");
            MainWindow.Instance.HandleError(e, "Couldn't load anime");
        }
        catch (Exception)
        {
            // Replaced by a newer load.
        }
        finally
        {
            if (_loadCts == cts)
            {
                LoadingRing.IsActive = false;
                RefreshButton.IsEnabled = true;
                UpdateAge();
            }
        }
    }

    public void UpdateAge() => UpdatedText.Text = Ui.LastUpdated(_updatedAt);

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
            _loadCts?.Cancel();
            _query = "";
            _updatedAt = null;
            UpdateAge();
            LoadingRing.IsActive = false;
            RefreshButton.IsEnabled = false;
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
        MainWindow.Instance.ShowDetails((MediaItem)e.ClickedItem);
}
