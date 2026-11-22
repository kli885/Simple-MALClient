using MalClient.Core;
using MalClient.Core.Auth;
using MalClient.Core.Models;
using MalClient.Services;
using MalClient.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace MalClient.Controls;

/// <summary>The right-hand panel: anime details plus editing your list entry.</summary>
public sealed partial class DetailsPanel : UserControl
{
    private AnimeItem? _item;
    private CancellationTokenSource? _loadCts;
    private bool _populating;
    private bool _saving;

    public event EventHandler? CloseRequested;

    public DetailsPanel()
    {
        InitializeComponent();

        foreach (var status in Statuses.All)
            StatusBox.Items.Add(new ComboBoxItem { Content = Statuses.Display(status), Tag = status });
        for (var score = 0; score <= 10; score++)
            ScoreBox.Items.Add(new ComboBoxItem { Content = Formatting.ScoreLabel(score) });

        // If the entry is changed elsewhere (card quick menu), reflect it here.
        AppServices.Store.ListChanged += (_, _) =>
        {
            if (_item is not null && !_saving && ContentScroller.Visibility == Visibility.Visible)
                LoadMyListControls();
        };
    }

    public AnimeItem? CurrentItem => _item;

    public async void Show(AnimeItem item)
    {
        _item = item;
        _loadCts?.Cancel();
        var cts = _loadCts = new CancellationTokenSource();

        TitleText.Text = item.Title;
        ContentScroller.Visibility = Visibility.Collapsed;
        ErrorPanel.Visibility = Visibility.Collapsed;
        LoadingRing.IsActive = true;

        try
        {
            var anime = await AppServices.RequireApi().GetAnimeDetailsAsync(item.Id, cts.Token);
            if (cts.IsCancellationRequested) return;

            var (storeItem, statusChanged) = AppServices.Store.Upsert(anime, anime.MyListStatus);
            _item = storeItem;
            if (statusChanged) AppServices.Store.NotifyListChanged();

            Populate(anime);
            ContentScroller.Visibility = Visibility.Visible;
            ContentScroller.ChangeView(null, 0, null, disableAnimation: true);
        }
        catch (Exception e) when (!cts.IsCancellationRequested)
        {
            ErrorText.Text = $"Couldn't load details.\n{e.Message}";
            ErrorPanel.Visibility = Visibility.Visible;
            if (e is NotSignedInException) MainWindow.Instance.HandleError(e);
        }
        catch (Exception)
        {
            // A newer Show() call replaced this one.
        }
        finally
        {
            if (_loadCts == cts) LoadingRing.IsActive = false;
        }
    }

    private void Populate(Anime a)
    {
        TitleText.Text = a.Title;
        var picture = a.MainPicture?.Large ?? a.MainPicture?.Medium;
        Poster.Source = picture is null ? null : new BitmapImage(new Uri(picture));

        ScoreText.Text = a.Mean is > 0 ? a.Mean.Value.ToString("0.00") : "N/A";
        ScoredByText.Text = a.NumScoringUsers is > 0 ? $"{a.NumScoringUsers:N0} ratings" : "";
        RankText.Text = a.Rank is > 0 ? $"#{a.Rank:N0}" : "N/A";
        PopularityText.Text = a.Popularity is > 0 ? $"#{a.Popularity:N0}" : "N/A";
        MembersText.Text = a.NumListUsers is > 0 ? a.NumListUsers.Value.ToString("N0") : "N/A";

        var altTitles = new List<string>();
        if (!string.IsNullOrWhiteSpace(a.AlternativeTitles?.En) && a.AlternativeTitles.En != a.Title)
            altTitles.Add(a.AlternativeTitles.En);
        if (!string.IsNullOrWhiteSpace(a.AlternativeTitles?.Ja))
            altTitles.Add(a.AlternativeTitles.Ja);
        AltTitlesText.Text = string.Join("\n", altTitles);
        AltTitlesText.Visibility = Ui.VisibleIf(altTitles.Count > 0);

        SynopsisText.Text = string.IsNullOrWhiteSpace(a.Synopsis) ? "No synopsis yet." : a.Synopsis.Trim();
        BackgroundText.Text = a.Background?.Trim() ?? "";
        BackgroundSection.Visibility = Ui.VisibleIf(!string.IsNullOrWhiteSpace(a.Background));

        InfoPanel.Children.Clear();
        AddInfo("Type", Formatting.MediaType(a.MediaType));
        AddInfo("Episodes", a.NumEpisodes is > 0 ? a.NumEpisodes.Value.ToString() : "Unknown");
        AddInfo("Status", Formatting.AiringStatus(a.Status));
        AddInfo("Aired", AiredText(a));
        AddInfo("Premiered", Formatting.Season(a.StartSeason));
        AddInfo("Broadcast", Formatting.BroadcastText(a.Broadcast));
        AddInfo("Studios", string.Join(", ", a.Studios?.Select(s => s.Name) ?? []));
        AddInfo("Source", Formatting.Humanize(a.Source));
        AddInfo("Genres", string.Join(", ", a.Genres?.Select(g => g.Name) ?? []));
        AddInfo("Duration", Formatting.EpisodeDuration(a.AverageEpisodeDuration));
        AddInfo("Rating", Formatting.Rating(a.Rating));

        RelatedPanel.Children.Clear();
        foreach (var group in (a.RelatedAnime ?? []).GroupBy(r => r.RelationTypeFormatted ?? Formatting.Humanize(r.RelationType)))
        {
            RelatedPanel.Children.Add(new TextBlock
            {
                Text = group.Key,
                FontSize = 12,
                Margin = new Thickness(0, 6, 0, 0),
                Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            });
            foreach (var related in group)
                RelatedPanel.Children.Add(AnimeLink(related.Node, null));
        }
        RelatedSection.Visibility = Ui.VisibleIf(RelatedPanel.Children.Count > 0);

        RecommendationsPanel.Children.Clear();
        foreach (var rec in (a.Recommendations ?? []).Take(10))
            RecommendationsPanel.Children.Add(AnimeLink(rec.Node, $"{rec.NumRecommendations} users"));
        RecommendationsSection.Visibility = Ui.VisibleIf(RecommendationsPanel.Children.Count > 0);

        MalLink.NavigateUri = new Uri($"https://myanimelist.net/anime/{a.Id}");

        LoadMyListControls();
    }

    private static string AiredText(Anime a)
    {
        if (string.IsNullOrEmpty(a.StartDate)) return "";
        if (a.MediaType == "movie" || a.StartDate == a.EndDate) return a.StartDate;
        return $"{a.StartDate} to {(string.IsNullOrEmpty(a.EndDate) ? "?" : a.EndDate)}";
    }

    private void AddInfo(string label, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(new TextBlock
        {
            Text = label,
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
        });
        var valueText = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        Grid.SetColumn(valueText, 1);
        row.Children.Add(valueText);
        InfoPanel.Children.Add(row);
    }

    private HyperlinkButton AnimeLink(Anime node, string? suffix)
    {
        var link = new HyperlinkButton
        {
            Content = suffix is null ? node.Title : $"{node.Title}  ({suffix})",
            Padding = new Thickness(4, 2, 4, 2),
        };
        link.Click += (_, _) => Show(AppServices.Store.GetOrCreate(node));
        return link;
    }

    // ---- My list editing ----

    private void LoadMyListControls()
    {
        if (_item is not { } item) return;
        _populating = true;
        try
        {
            StatusBox.SelectedIndex = item.IsOnList ? Array.IndexOf(Statuses.All, item.MyStatus) : -1;
            EpisodesBox.Maximum = item.NumEpisodes > 0 ? item.NumEpisodes : double.MaxValue;
            EpisodesBox.Value = item.MyEpisodes;
            TotalEpisodesText.Text = $"of {item.EpisodesTotalText}";
            ScoreBox.SelectedIndex = item.MyScore;
            RewatchingBox.IsChecked = item.IsRewatching;

            SaveButton.Content = item.IsOnList ? "Save" : "Add to list";
            SaveButton.IsEnabled = !item.IsOnList;
            RemoveButton.Visibility = Ui.VisibleIf(item.IsOnList);
            SaveStatusText.Text = "";
        }
        finally
        {
            _populating = false;
        }
    }

    private string? SelectedStatus => (StatusBox.SelectedItem as ComboBoxItem)?.Tag as string;

    private int SelectedEpisodes => double.IsNaN(EpisodesBox.Value) ? 0 : (int)EpisodesBox.Value;

    private void MarkDirty()
    {
        SaveButton.IsEnabled = true;
        SaveStatusText.Text = _item?.IsOnList == true ? "Unsaved changes" : "";
    }

    private void StatusBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_populating || _item is null) return;
        // Marking as completed fills in all episodes, like the website does.
        if (SelectedStatus == Statuses.Completed && _item.NumEpisodes > 0)
            SetEpisodesQuietly(_item.NumEpisodes);
        MarkDirty();
    }

    private void EpisodesBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_populating || _item is null) return;
        var episodes = SelectedEpisodes;
        var status = SelectedStatus;
        if (_item.NumEpisodes > 0 && episodes >= _item.NumEpisodes && status is null or Statuses.Watching or Statuses.PlanToWatch)
            SetStatusQuietly(Statuses.Completed);
        else if (episodes > 0 && status is null or Statuses.PlanToWatch)
            SetStatusQuietly(Statuses.Watching);
        MarkDirty();
    }

    private void ScoreBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_populating) MarkDirty();
    }

    private void RewatchingBox_Click(object sender, RoutedEventArgs e) => MarkDirty();

    private void SetEpisodesQuietly(int value)
    {
        _populating = true;
        EpisodesBox.Value = value;
        _populating = false;
    }

    private void SetStatusQuietly(string status)
    {
        _populating = true;
        StatusBox.SelectedIndex = Array.IndexOf(Statuses.All, status);
        _populating = false;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_item is not { } item) return;
        var update = new AnimeListUpdate
        {
            Status = SelectedStatus ?? (SelectedEpisodes > 0 ? Statuses.Watching : Statuses.PlanToWatch),
            Score = Math.Max(0, ScoreBox.SelectedIndex),
            NumWatchedEpisodes = SelectedEpisodes,
            IsRewatching = RewatchingBox.IsChecked == true,
        };

        _saving = true;
        SaveButton.IsEnabled = false;
        SaveStatusText.Text = "Saving…";
        try
        {
            var saved = await AppServices.RequireApi().UpdateMyListStatusAsync(item.Id, update, CancellationToken.None);
            var statusChanged = item.ApplyListStatus(saved);
            _saving = false;
            if (statusChanged) AppServices.Store.NotifyListChanged();
            if (_item == item)
            {
                LoadMyListControls();
                SaveStatusText.Text = "Saved";
            }
        }
        catch (Exception ex)
        {
            if (_item == item)
            {
                SaveStatusText.Text = "Not saved";
                SaveButton.IsEnabled = true;
            }
            MainWindow.Instance.HandleError(ex, $"Couldn't save {item.Title}");
        }
        finally
        {
            _saving = false;
        }
    }

    private async void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (_item is not { } item) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Remove from your list?",
            Content = $"{item.Title} and its progress and score will be removed from your MyAnimeList list.",
            PrimaryButtonText = "Remove",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        try
        {
            await AppServices.RequireApi().RemoveFromMyListAsync(item.Id, CancellationToken.None);
            if (item.ApplyListStatus(null)) AppServices.Store.NotifyListChanged();
            if (_item == item) LoadMyListControls();
        }
        catch (Exception ex)
        {
            MainWindow.Instance.HandleError(ex, $"Couldn't remove {item.Title}");
        }
    }

    private void Retry_Click(object sender, RoutedEventArgs e)
    {
        if (_item is not null) Show(_item);
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        _loadCts?.Cancel();
        _item = null;
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}
