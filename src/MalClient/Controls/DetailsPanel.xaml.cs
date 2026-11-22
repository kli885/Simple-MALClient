using MalClient.Core;
using MalClient.Core.Auth;
using MalClient.Core.Models;
using MalClient.Services;
using MalClient.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace MalClient.Controls;

/// <summary>The right-hand panel: anime or manga details plus editing your list entry.</summary>
public sealed partial class DetailsPanel : UserControl
{
    private const double MinPanelWidth = 340;
    private const double MinRoomForGrid = 440; // keep at least this much of the window for the cards

    private MediaItem? _item;
    private MediaKind? _statusOptionsKind;
    private CancellationTokenSource? _loadCts;
    private bool _populating;
    private bool _saving;

    private bool _resizing;
    private double _resizeStartX;
    private double _resizeStartWidth;

    public event EventHandler? CloseRequested;

    public DetailsPanel()
    {
        InitializeComponent();
        Width = Math.Max(MinPanelWidth, AppSettings.Current.DetailsPanelWidth);

        for (var score = 0; score <= 10; score++)
            ScoreBox.Items.Add(new ComboBoxItem { Content = Formatting.ScoreLabel(score) });

        // If the entry is changed elsewhere (card quick menu), reflect it here.
        AppServices.Store.ListChanged += (_, _) =>
        {
            if (_item is not null && !_saving && ContentScroller.Visibility == Visibility.Visible)
                LoadMyListControls();
        };
    }

    public async void Show(MediaItem item)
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
            var api = AppServices.RequireApi();
            MediaBase media;
            MediaItem storeItem;
            bool statusChanged;
            if (item.IsAnime)
            {
                var anime = await api.GetAnimeDetailsAsync(item.Id, cts.Token);
                if (cts.IsCancellationRequested) return;
                (storeItem, statusChanged) = AppServices.Store.Upsert(anime, anime.MyListStatus);
                media = anime;
            }
            else
            {
                var manga = await api.GetMangaDetailsAsync(item.Id, cts.Token);
                if (cts.IsCancellationRequested) return;
                (storeItem, statusChanged) = AppServices.Store.Upsert(manga, manga.MyListStatus);
                media = manga;
            }

            _item = storeItem;
            if (statusChanged) AppServices.Store.NotifyListChanged();

            Populate(media);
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

    // ---- Details ----

    private void Populate(MediaBase m)
    {
        TitleText.Text = m.Title;
        var picture = m.MainPicture?.Large ?? m.MainPicture?.Medium;
        Poster.Source = picture is null ? null : new BitmapImage(new Uri(picture));

        ScoreText.Text = m.Mean is > 0 ? m.Mean.Value.ToString("0.00") : "N/A";
        ScoredByText.Text = m.NumScoringUsers is > 0 ? $"{m.NumScoringUsers:N0} ratings" : "";
        RankText.Text = m.Rank is > 0 ? $"#{m.Rank:N0}" : "N/A";
        PopularityText.Text = m.Popularity is > 0 ? $"#{m.Popularity:N0}" : "N/A";
        MembersText.Text = m.NumListUsers is > 0 ? m.NumListUsers.Value.ToString("N0") : "N/A";

        var altTitles = new List<string>();
        if (!string.IsNullOrWhiteSpace(m.AlternativeTitles?.En) && m.AlternativeTitles.En != m.Title)
            altTitles.Add(m.AlternativeTitles.En);
        if (!string.IsNullOrWhiteSpace(m.AlternativeTitles?.Ja))
            altTitles.Add(m.AlternativeTitles.Ja);
        AltTitlesText.Text = string.Join("\n", altTitles);
        AltTitlesText.Visibility = Ui.VisibleIf(altTitles.Count > 0);

        SynopsisText.Text = string.IsNullOrWhiteSpace(m.Synopsis) ? "No synopsis yet." : m.Synopsis.Trim();
        BackgroundText.Text = m.Background?.Trim() ?? "";
        BackgroundSection.Visibility = Ui.VisibleIf(!string.IsNullOrWhiteSpace(m.Background));

        InfoPanel.Children.Clear();
        if (m is Anime anime) AddAnimeInfo(anime);
        else if (m is Manga manga) AddMangaInfo(manga);

        PopulateRelated(m);
        PopulateRecommendations(m);

        MalLink.NavigateUri = new Uri(_item!.MalUrl);
        LoadMyListControls();
    }

    private void AddAnimeInfo(Anime a)
    {
        AddInfo("Type", Formatting.MediaType(a.MediaType));
        AddInfo("Episodes", a.NumEpisodes is > 0 ? a.NumEpisodes.Value.ToString() : "Unknown");
        AddInfo("Status", Formatting.AiringStatus(a.Status));
        AddInfo("Aired", DateRange(a, a.MediaType == "movie"));
        AddInfo("Premiered", Formatting.Season(a.StartSeason));
        AddInfo("Broadcast", Formatting.BroadcastText(a.Broadcast));
        AddInfo("Studios", string.Join(", ", a.Studios?.Select(s => s.Name) ?? []));
        AddInfo("Source", Formatting.Humanize(a.Source));
        AddInfo("Genres", string.Join(", ", a.Genres?.Select(g => g.Name) ?? []));
        AddInfo("Duration", Formatting.EpisodeDuration(a.AverageEpisodeDuration));
        AddInfo("Rating", Formatting.Rating(a.Rating));
    }

    private void AddMangaInfo(Manga m)
    {
        AddInfo("Type", Formatting.MediaType(m.MediaType));
        AddInfo("Volumes", m.NumVolumes is > 0 ? m.NumVolumes.Value.ToString() : "Unknown");
        AddInfo("Chapters", m.NumChapters is > 0 ? m.NumChapters.Value.ToString() : "Unknown");
        AddInfo("Status", Formatting.AiringStatus(m.Status));
        AddInfo("Published", DateRange(m, m.MediaType == "one_shot"));
        AddInfo("Authors", string.Join(", ", m.Authors?.Select(a =>
            string.IsNullOrWhiteSpace(a.Role) ? a.Node.FullName : $"{a.Node.FullName} ({a.Role})") ?? []));
        AddInfo("Serialization", string.Join(", ", m.Serialization?.Select(s => s.Node.Name) ?? []));
        AddInfo("Genres", string.Join(", ", m.Genres?.Select(g => g.Name) ?? []));
    }

    private static string DateRange(MediaBase m, bool singleDate)
    {
        if (string.IsNullOrEmpty(m.StartDate)) return "";
        if (singleDate || m.StartDate == m.EndDate) return m.StartDate;
        return $"{m.StartDate} to {(string.IsNullOrEmpty(m.EndDate) ? "?" : m.EndDate)}";
    }

    private void AddInfo(string label, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(new TextBlock { Text = label, Foreground = SecondaryText });
        var valueText = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        Grid.SetColumn(valueText, 1);
        row.Children.Add(valueText);
        InfoPanel.Children.Add(row);
    }

    /// <summary>Related anime and manga together, grouped by relation ("Sequel", "Adaptation", …).</summary>
    private void PopulateRelated(MediaBase m)
    {
        var links = (m.RelatedAnime ?? [])
            .Select(r => (Group: Relation(r.RelationTypeFormatted, r.RelationType), r.Node.Title, Kind: MediaKind.Anime,
                Open: (Func<MediaItem>)(() => AppServices.Store.GetOrCreate(r.Node))))
            .Concat((m.RelatedManga ?? [])
                .Select(r => (Group: Relation(r.RelationTypeFormatted, r.RelationType), r.Node.Title, Kind: MediaKind.Manga,
                    Open: (Func<MediaItem>)(() => AppServices.Store.GetOrCreate(r.Node)))));

        RelatedPanel.Children.Clear();
        foreach (var group in links.GroupBy(l => l.Group))
        {
            RelatedPanel.Children.Add(new TextBlock
            {
                Text = group.Key,
                FontSize = 12,
                Margin = new Thickness(0, 6, 0, 0),
                Foreground = SecondaryText,
            });
            foreach (var link in group)
            {
                // Say "(Manga)" / "(Anime)" when the link leads to the other kind.
                var suffix = link.Kind == _item!.Kind ? null : link.Kind.ToString();
                RelatedPanel.Children.Add(Link(link.Title, suffix, link.Open));
            }
        }
        RelatedSection.Visibility = Ui.VisibleIf(RelatedPanel.Children.Count > 0);
    }

    private static string Relation(string? formatted, string? raw) => formatted ?? Formatting.Humanize(raw);

    private void PopulateRecommendations(MediaBase m)
    {
        var recs = m switch
        {
            Anime a => (a.Recommendations ?? []).Select(r => (r.Node.Title, r.NumRecommendations,
                Open: (Func<MediaItem>)(() => AppServices.Store.GetOrCreate(r.Node)))),
            Manga g => (g.Recommendations ?? []).Select(r => (r.Node.Title, r.NumRecommendations,
                Open: (Func<MediaItem>)(() => AppServices.Store.GetOrCreate(r.Node)))),
            _ => [],
        };

        RecommendationsPanel.Children.Clear();
        foreach (var rec in recs.Take(10))
            RecommendationsPanel.Children.Add(Link(rec.Title, $"{rec.NumRecommendations} users", rec.Open));
        RecommendationsSection.Visibility = Ui.VisibleIf(RecommendationsPanel.Children.Count > 0);
    }

    private HyperlinkButton Link(string title, string? suffix, Func<MediaItem> open)
    {
        var link = new HyperlinkButton
        {
            Content = suffix is null ? title : $"{title}  ({suffix})",
            Padding = new Thickness(4, 2, 4, 2),
        };
        link.Click += (_, _) => Show(open());
        return link;
    }

    private static Brush SecondaryText => (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];

    // ---- My list editing ----

    private void LoadMyListControls()
    {
        if (_item is not { } item) return;
        _populating = true;
        try
        {
            // Anime and manga have different status names (Watching vs Reading).
            if (_statusOptionsKind != item.Kind)
            {
                StatusBox.Items.Clear();
                foreach (var status in Statuses.For(item.Kind))
                    StatusBox.Items.Add(new ComboBoxItem { Content = Statuses.Display(status), Tag = status });
                _statusOptionsKind = item.Kind;
            }

            StatusBox.SelectedIndex = item.IsOnList ? Array.IndexOf(Statuses.For(item.Kind), item.MyStatus) : -1;

            UnitsBox.Header = item.IsAnime ? "Episodes" : "Chapters";
            UnitsBox.Maximum = item.TotalUnits > 0 ? item.TotalUnits : double.MaxValue;
            UnitsBox.Value = item.MyUnits;
            TotalUnitsText.Text = $"of {item.TotalUnitsText}";

            VolumesPanel.Visibility = Ui.VisibleIf(!item.IsAnime);
            VolumesBox.Maximum = item.NumVolumes > 0 ? item.NumVolumes : double.MaxValue;
            VolumesBox.Value = item.MyVolumes;
            TotalVolumesText.Text = $"of {(item.NumVolumes > 0 ? item.NumVolumes : "?")}";

            ScoreBox.SelectedIndex = item.MyScore;
            RepeatingBox.Content = item.IsAnime ? "Rewatching" : "Rereading";
            RepeatingBox.IsChecked = item.IsRepeating;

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

    private static int ValueOf(NumberBox box) => double.IsNaN(box.Value) ? 0 : (int)box.Value;

    private void MarkDirty()
    {
        SaveButton.IsEnabled = true;
        SaveStatusText.Text = _item?.IsOnList == true ? "Unsaved changes" : "";
    }

    private void StatusBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_populating || _item is null) return;
        // Marking as completed fills in all episodes/chapters/volumes, like the website does.
        if (SelectedStatus == Statuses.Completed)
            FillToTotals();
        MarkDirty();
    }

    private void UnitsBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_populating || _item is not { } item) return;
        var units = ValueOf(UnitsBox);
        var status = SelectedStatus;
        var notStarted = status is null || status == Statuses.Planned(item.Kind);

        if (item.TotalUnits > 0 && units >= item.TotalUnits && (notStarted || status == Statuses.InProgress(item.Kind)))
        {
            SetStatusQuietly(Statuses.Completed);
            FillToTotals();
        }
        else if (units > 0 && notStarted)
        {
            SetStatusQuietly(Statuses.InProgress(item.Kind));
        }
        MarkDirty();
    }

    private void VolumesBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_populating || _item is not { } item) return;
        var status = SelectedStatus;
        if (ValueOf(VolumesBox) > 0 && (status is null || status == Statuses.Planned(item.Kind)))
            SetStatusQuietly(Statuses.InProgress(item.Kind));
        MarkDirty();
    }

    private void ScoreBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_populating) MarkDirty();
    }

    private void RepeatingBox_Click(object sender, RoutedEventArgs e) => MarkDirty();

    private void FillToTotals()
    {
        if (_item is not { } item) return;
        _populating = true;
        if (item.TotalUnits > 0) UnitsBox.Value = item.TotalUnits;
        if (!item.IsAnime && item.NumVolumes > 0) VolumesBox.Value = item.NumVolumes;
        _populating = false;
    }

    private void SetStatusQuietly(string status)
    {
        if (_item is null) return;
        _populating = true;
        StatusBox.SelectedIndex = Array.IndexOf(Statuses.For(_item.Kind), status);
        _populating = false;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_item is not { } item) return;
        var units = ValueOf(UnitsBox);
        var change = new ListChange(
            Status: SelectedStatus ?? (units > 0 ? Statuses.InProgress(item.Kind) : Statuses.Planned(item.Kind)),
            Score: Math.Max(0, ScoreBox.SelectedIndex),
            Units: units,
            Volumes: item.IsAnime ? null : ValueOf(VolumesBox),
            IsRepeating: RepeatingBox.IsChecked == true);

        _saving = true;
        SaveButton.IsEnabled = false;
        SaveStatusText.Text = "Saving…";
        try
        {
            await MediaActions.SaveAsync(item, change);
            _saving = false;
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
            await MediaActions.RemoveAsync(item);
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

    // ---- Resizing by dragging the left edge ----

    private void ResizeGrip_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        _resizing = ResizeGrip.CapturePointer(e.Pointer);
        // Positions are relative to the whole window, which doesn't move while the panel resizes.
        _resizeStartX = e.GetCurrentPoint(null).Position.X;
        _resizeStartWidth = ActualWidth;
        e.Handled = true;
    }

    private void ResizeGrip_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_resizing) return;
        var x = e.GetCurrentPoint(null).Position.X;
        var max = Math.Max(MinPanelWidth, XamlRoot.Size.Width - MinRoomForGrid);
        // Dragging left (smaller x) makes the panel wider.
        Width = Math.Clamp(_resizeStartWidth + (_resizeStartX - x), MinPanelWidth, max);
        e.Handled = true;
    }

    private void ResizeGrip_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_resizing) return;
        _resizing = false;
        ResizeGrip.ReleasePointerCaptures();
        AppSettings.Current.DetailsPanelWidth = Width;
        AppSettings.Current.Save();
    }
}
