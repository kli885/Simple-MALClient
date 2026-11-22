using MalClient.Controls;
using MalClient.Core;
using MalClient.Services;
using MalClient.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace MalClient.Pages;

public sealed partial class AnimeListPage : Page
{
    private string _tab = Statuses.Watching;
    private string _sort = "updated";
    private bool _descending = true;
    private bool _loading;
    private List<AnimeItem> _shown = [];

    public AnimeListPage()
    {
        InitializeComponent();
        AppServices.Store.ListChanged += (_, _) => ApplyFilter();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (AppServices.Store.ListLoaded)
            ApplyFilter();
        else
            await LoadAsync(force: false);
    }

    private async Task LoadAsync(bool force)
    {
        if (_loading) return;
        _loading = true;
        LoadingRing.IsActive = true;
        EmptyText.Visibility = Visibility.Collapsed;
        try
        {
            await AppServices.Store.LoadMyListAsync(force);
        }
        catch (Exception ex)
        {
            MainWindow.Instance.HandleError(ex, "Couldn't load your anime list");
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
        var items = AppServices.Store.ListItems;
        if (_tab != "all") items = items.Where(i => i.MyStatus == _tab);

        items = _sort switch
        {
            "title" => Order(items, i => i.Title, StringComparer.CurrentCultureIgnoreCase),
            "score" => Order(items, i => i.MyScore),
            "mean" => Order(items, i => i.Mean),
            "progress" => Order(items, i => i.MyEpisodes),
            _ => Order(items, i => i.UpdatedAt ?? DateTimeOffset.MinValue),
        };

        _shown = items.ToList();
        AnimeGrid.ItemsSource = _shown;

        var tabName = (Tabs.SelectedItem?.Text) ?? "";
        HeaderText.Text = AppServices.UserName is { } name ? $"{name} - {tabName}" : tabName;
        UpdatedText.Text = AppServices.Store.ListLoadedAt is { } at ? $"Last updated {at:t}" : "";

        EmptyText.Text = AppServices.Store.ListLoaded ? "Nothing here yet." : "";
        EmptyText.Visibility = Ui.VisibleIf(_shown.Count == 0 && !_loading);
    }

    private IEnumerable<AnimeItem> Order<TKey>(IEnumerable<AnimeItem> items, Func<AnimeItem, TKey> key, IComparer<TKey>? comparer = null)
    {
        var ordered = _descending ? items.OrderByDescending(key, comparer) : items.OrderBy(key, comparer);
        return ordered.ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase);
    }

    private void Tabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        _tab = sender.SelectedItem?.Tag as string ?? Statuses.Watching;
        ApplyFilter();
    }

    private void Sort_Click(object sender, RoutedEventArgs e)
    {
        _sort = (string)((FrameworkElement)sender).Tag;
        // Titles read naturally A→Z; numbers and dates read best highest/newest first.
        _descending = _sort != "title";
        DescendingToggle.IsChecked = _descending;
        ApplyFilter();
    }

    private void Descending_Click(object sender, RoutedEventArgs e)
    {
        _descending = DescendingToggle.IsChecked;
        ApplyFilter();
    }

    private void AnimeGrid_ItemClick(object sender, ItemClickEventArgs e) =>
        MainWindow.Instance.ShowDetails((AnimeItem)e.ClickedItem);

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync(force: true);

    private void Random_Click(object sender, RoutedEventArgs e)
    {
        if (_shown.Count == 0) return;
        var pick = _shown[Random.Shared.Next(_shown.Count)];
        AnimeGrid.ScrollIntoView(pick);
        MainWindow.Instance.ShowDetails(pick);
    }
}
