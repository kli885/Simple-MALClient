using MalClient.Controls;
using MalClient.Core;
using MalClient.Services;
using MalClient.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace MalClient.Pages;

/// <summary>The user's own anime list or manga list (navigate here with a MediaKind).</summary>
public sealed partial class MyListPage : Page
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
    private bool _loading;
    private bool _buildingTabs;
    private List<MediaItem> _shown = [];

    public MyListPage()
    {
        InitializeComponent();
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

        if (AppServices.Store.IsListLoaded(_kind))
            ApplyFilter();
        else
            await LoadAsync(force: false);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        AppServices.Store.ListChanged -= Store_ListChanged;
    }

    private void Store_ListChanged(object? sender, EventArgs e) => ApplyFilter();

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
        LoadingRing.IsActive = true;
        EmptyText.Visibility = Visibility.Collapsed;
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
            ApplyFilter();
        }
    }

    private void ApplyFilter()
    {
        var items = AppServices.Store.ListItems(_kind);
        if (_state.Tab != "all") items = items.Where(i => i.MyStatus == _state.Tab);

        items = _state.Sort switch
        {
            "title" => Order(items, i => i.Title, StringComparer.CurrentCultureIgnoreCase),
            "score" => Order(items, i => i.MyScore),
            "mean" => Order(items, i => i.Mean),
            "progress" => Order(items, i => i.MyUnits),
            _ => Order(items, i => i.UpdatedAt ?? DateTimeOffset.MinValue),
        };

        _shown = items.ToList();
        MediaGrid.ItemsSource = _shown;

        // e.g. "PlutoMonkey - Watching" or "PlutoMonkey - Reading manga"
        var tabName = Tabs.SelectedItem?.Text ?? "";
        var title = _kind == MediaKind.Anime ? tabName : $"{tabName} manga";
        HeaderText.Text = AppServices.UserName is { } name ? $"{name} - {title}" : title;
        UpdatedText.Text = AppServices.Store.ListLoadedAt(_kind) is { } at ? $"Last updated {at:t}" : "";

        EmptyText.Text = AppServices.Store.IsListLoaded(_kind) ? "Nothing here yet." : "";
        EmptyText.Visibility = Ui.VisibleIf(_shown.Count == 0 && !_loading);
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

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync(force: true);

    private void Random_Click(object sender, RoutedEventArgs e)
    {
        if (_shown.Count == 0) return;
        var pick = _shown[Random.Shared.Next(_shown.Count)];
        MediaGrid.ScrollIntoView(pick);
        MainWindow.Instance.ShowDetails(pick);
    }
}
