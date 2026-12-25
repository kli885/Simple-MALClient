using System.Collections.ObjectModel;
using SimpleMALClient.Controls;
using SimpleMALClient.Core;
using SimpleMALClient.Services;
using SimpleMALClient.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Windows.System;

namespace SimpleMALClient.Pages;

/// <summary>The user's own anime list or manga list (navigate here with a MediaKind).</summary>
public sealed partial class MyListPage : Page, IRefreshable
{
    /// <summary>Tab and sort choices, remembered separately for anime and manga while the app is open.</summary>
    private sealed class ViewState(string tab)
    {
        public string Tab { get; set; } = tab;
        public string Sort { get; set; } = "updated";
        public bool Descending { get; set; } = true;
    }

    private static readonly Dictionary<MediaKind, ViewState> States = new()
    {
        [MediaKind.Anime] = new ViewState(Statuses.Watching),
        [MediaKind.Manga] = new ViewState(Statuses.Reading),
    };

    private MediaKind _kind;
    private ViewState _state = States[MediaKind.Anime];
    private string[] _searchWords = []; // empty = not searching
    private bool _loading;
    private bool _buildingTabs;
    private DateTime _lastLoadStarted;
    // Checks whether the list is an hour old yet, while this page stays open.
    private readonly DispatcherTimer _ageTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private ObservableCollection<MediaItem> _shown = [];

    public MyListPage()
    {
        InitializeComponent();
        _ageTimer.Tick += AgeTimer_Tick;
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _kind = e.Parameter is MediaKind kind ? kind : MediaKind.Anime;
        _state = States[_kind];

        BuildTabs();
        ProgressSortItem.Text = _kind == MediaKind.Anime ? "Episodes watched" : "Chapters read";
        foreach (var item in SortMenu.Items.OfType<RadioMenuFlyoutItem>())
            item.IsChecked = (string)item.Tag == _state.Sort;
        DescendingToggle.IsChecked = _state.Descending;

        AppServices.Store.ListChanged += Store_ListChanged;
        _ageTimer.Start();

        // Show the copy saved on disk straight away, then download the current list behind it.
        await AppServices.Store.RestoreMyListAsync(_kind);
        ApplyFilter(keepPlace: true);
        if (!AppServices.Store.IsListCurrent(_kind))
            await LoadAsync(force: false);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        AppServices.Store.ListChanged -= Store_ListChanged;
        _ageTimer.Stop();
    }

    private async void AgeTimer_Tick(object? sender, object e)
    {
        var store = AppServices.Store;
        if (!store.IsListLoaded(_kind) || store.IsListCurrent(_kind)) return;
        if (!AppServices.Connection.IsReachable) return; // reconnecting refreshes the page anyway
        if (DateTime.Now - _lastLoadStarted < TimeSpan.FromMinutes(10)) return; // it just failed, so wait a bit
        await LoadAsync(force: false);
    }

    private void Store_ListChanged(object? sender, EventArgs e) => ApplyFilter(keepPlace: true);

    private void BuildTabs()
    {
        _buildingTabs = true;
        Tabs.Items.Clear();
        foreach (var status in Statuses.For(_kind).Append("all"))
        {
            Tabs.Items.Add(new SelectorBarItem
            {
                Text = status == "all" ? "All" : Statuses.Display(status),
                Tag = status,
                IsSelected = status == _state.Tab,
            });
        }
        _buildingTabs = false;
    }

    private async Task LoadAsync(bool force)
    {
        if (_loading) return;
        _loading = true;
        _lastLoadStarted = DateTime.Now;
        LoadingRing.IsActive = !AppServices.Store.IsListLoaded(_kind);
        UpdateHeader();
        try
        {
            await AppServices.Store.LoadMyListAsync(_kind, force);
        }
        catch (Exception ex)
        {
            MainWindow.Instance.HandleError(ex, $"Couldn't load your {(_kind == MediaKind.Anime ? "anime" : "manga")} list");
        }
        finally
        {
            _loading = false;
            LoadingRing.IsActive = false;
            ApplyFilter(keepPlace: true);
        }
    }

    /// <param name="keepPlace">Update the cards in place rather than starting again from the top.</param>
    private void ApplyFilter(bool keepPlace = false)
    {
        var items = AppServices.Store.ListItems(_kind);
        var matchesInAllTabs = 0;
        if (_searchWords.Length > 0)
        {
            var matches = items.Where(i => i.MatchesSearch(_searchWords)).ToList();
            matchesInAllTabs = matches.Count;
            items = matches;
        }
        if (_state.Tab != "all") items = items.Where(i => i.MyStatus == _state.Tab);

        items = _state.Sort switch
        {
            "title" => Order(items, i => i.Title, StringComparer.CurrentCultureIgnoreCase),
            "score" => Order(items, i => i.MyScore),
            "mean" => Order(items, i => i.Mean),
            "progress" => Order(items, i => i.MyUnits),
            _ => Order(items, i => i.UpdatedAt ?? DateTimeOffset.MinValue),
        };

        var target = items.ToList();
        if (!keepPlace || MediaGrid.ItemsSource is null || !ListSync.TryUpdate(_shown, target))
        {
            _shown = new ObservableCollection<MediaItem>(target);
            MediaGrid.ItemsSource = _shown;
        }

        UpdateHeader();

        var isLoaded = AppServices.Store.IsListLoaded(_kind);
        EmptyText.Text = !isLoaded ? ""
            : _searchWords.Length == 0 ? "Nothing here yet."
            : _state.Tab == "all" ? $"Nothing on your list matches “{SearchBox.Text.Trim()}”."
            : $"Nothing in {Tabs.SelectedItem?.Text} matches “{SearchBox.Text.Trim()}”.";
        // Only reached with an empty tab, so any matches are all in the other tabs.
        SearchAllButton.Content = matchesInAllTabs == 1 ? "Show 1 match in another tab" : $"Show {matchesInAllTabs} matches in other tabs";
        SearchAllButton.Visibility = Ui.VisibleIf(isLoaded && matchesInAllTabs > 0);
        EmptyPanel.Visibility = Ui.VisibleIf(_shown.Count == 0);
    }

    // ---- Search ----

    private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        var words = TitleSearch.Words(sender.Text);
        if (words.Length == 0 && _searchWords.Length == 0) return;
        _searchWords = words;
        ApplyFilter(keepPlace: true); // so cards that still match stay put instead of reloading
        if (_shown.Count > 0) MediaGrid.ScrollIntoView(_shown[0]);
    }

    /// <summary>Ctrl+F: go to the search box, with what's in it selected so typing replaces it.</summary>
    private void SearchShortcut_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        SearchBox.Focus(FocusState.Keyboard);
        FindTextBox(SearchBox)?.SelectAll();
    }

    /// <summary>Esc clears the search; with nothing to clear, it goes back to the cards.</summary>
    private void SearchBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape) return;
        e.Handled = true;
        if (SearchBox.Text.Length > 0) SearchBox.Text = "";
        else MediaGrid.Focus(FocusState.Programmatic);
    }

    private void SearchAll_Click(object sender, RoutedEventArgs e) =>
        Tabs.SelectedItem = Tabs.Items.First(i => (string)i.Tag == "all");

    /// <summary>The text box inside an AutoSuggestBox, which has no SelectAll of its own.</summary>
    private static TextBox? FindTextBox(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if ((child as TextBox ?? FindTextBox(child)) is { } found) return found;
        }
        return null;
    }

    /// <summary>Below this width the title, "Last updated" and the search box don't fit on one row.</summary>
    private const double OneRowWidth = 820;

    private void Page_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < OneRowWidth;
        Grid.SetRow(SearchBox, narrow ? 1 : 0);
        Grid.SetColumn(SearchBox, narrow ? 0 : 1);
        Grid.SetColumnSpan(SearchBox, narrow ? 2 : 1);
        SearchBox.Width = narrow ? double.NaN : 240; // NaN = auto, so it fills the row
        SearchBox.Margin = new Thickness(0, narrow ? 8 : 0, 0, 0);
    }

    public void UpdateHeader()
    {
        // e.g. "PlutoMonkey - Watching" or "PlutoMonkey - Reading manga"
        var tabName = Tabs.SelectedItem?.Text ?? "";
        var title = _kind == MediaKind.Anime ? tabName : $"{tabName} manga";
        HeaderText.Text = AppServices.UserName is { } name ? $"{name} - {title}" : title;
        UpdateAge();
    }

    public void UpdateAge()
    {
        // The anime list always says how old it is; the manga list only while offline, like the other pages.
        var always = _kind == MediaKind.Anime;
        var at = AppServices.Store.ListLoadedAt(_kind);
        UpdatedText.Text = always && _loading && at is not null ? "Updating…" : Ui.LastUpdated(at, always);
    }

    private IEnumerable<MediaItem> Order<TKey>(IEnumerable<MediaItem> items, Func<MediaItem, TKey> key, IComparer<TKey>? comparer = null)
    {
        var ordered = _state.Descending ? items.OrderByDescending(key, comparer) : items.OrderBy(key, comparer);
        return ordered.ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase);
    }

    private void Tabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_buildingTabs || sender.SelectedItem?.Tag is not string tab) return;
        _state.Tab = tab;
        ApplyFilter();
    }

    private void Sort_Click(object sender, RoutedEventArgs e)
    {
        _state.Sort = (string)((FrameworkElement)sender).Tag;
        // Titles read naturally A→Z; numbers and dates read best highest/newest first.
        _state.Descending = _state.Sort != "title";
        DescendingToggle.IsChecked = _state.Descending;
        ApplyFilter();
    }

    private void Descending_Click(object sender, RoutedEventArgs e)
    {
        _state.Descending = DescendingToggle.IsChecked;
        ApplyFilter();
    }

    private void MediaGrid_ItemClick(object sender, ItemClickEventArgs e) =>
        MainWindow.Instance.ShowDetails((MediaItem)e.ClickedItem);

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    public Task RefreshAsync() => LoadAsync(force: true);

    private void Random_Click(object sender, RoutedEventArgs e)
    {
        if (_shown.Count == 0) return;
        var pick = _shown[Random.Shared.Next(_shown.Count)];
        MainWindow.Instance.ShowDetails(pick);
        MediaGrid.UpdateLayout(); // opening the details can change the number of columns, so do that first
        MediaGrid.ScrollIntoView(pick);
    }
}
