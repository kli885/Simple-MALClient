using SimpleMALClient.Core;
using SimpleMALClient.Core.Api;
using SimpleMALClient.Core.Auth;
using SimpleMALClient.Core.Models;
using SimpleMALClient.Services;
using SimpleMALClient.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace SimpleMALClient.Controls;

/// <summary>The right-hand panel: anime or manga details plus editing your list entry.</summary>
public sealed partial class DetailsPanel : UserControl
{
    private const double MinPanelWidth = 340;
    private const double MinRoomForGrid = 440; // keep at least this much of the window for the cards

    private MediaItem? _item;

    /// <summary>The title that's open or, once the panel is closed, the last one that was.</summary>
    public static MediaItem? LastShown { get; private set; }
    private MediaKind? _statusOptionsKind;
    private CancellationTokenSource? _loadCts;
    private bool _populating;
    private bool _saving;
    private bool _dirty;

    // The "More options" fields as last loaded/saved, so Save only sends what you actually changed.
    private ListEntryExtras _extras = ListEntryExtras.Empty;
    private bool _startDateEdited;
    private bool _finishDateEdited;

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
        MoreOptions.IsExpanded = AppSettings.Current.DetailsMoreOptionsExpanded;

        // If the entry is changed elsewhere (card quick menu), reflect it here, unless you're mid-edit.
        AppServices.Store.ListChanged += (_, _) =>
        {
            if (_item is not null && !_saving && !_dirty && ContentScroller.Visibility == Visibility.Visible)
                LoadMyListControls();
        };
    }

    // ---- History (back / forward), like a browser's ----

    private const int MaxHistory = 100;

    /// <summary>One title you opened, plus how far down you'd scrolled, so Back returns you to the same spot.</summary>
    private sealed class HistoryEntry(MediaItem item)
    {
        public MediaItem Item { get; set; } = item;
        public double ScrollOffset { get; set; }
    }

    private readonly List<HistoryEntry> _history = [];
    private int _historyIndex = -1;

    public bool CanGoBack => _historyIndex > 0;
    public bool CanGoForward => _historyIndex < _history.Count - 1;

    /// <summary>Opens a title as a new step in the history (dropping anything you'd gone "back" past).</summary>
    public void Show(MediaItem item)
    {
        if (_historyIndex >= 0 && SameTitle(_history[_historyIndex].Item, item))
        {
            // Clicking the title that's already open: just refresh it, no duplicate history step.
            Load(item, 0);
            return;
        }

        RememberScroll();
        _history.RemoveRange(_historyIndex + 1, _history.Count - _historyIndex - 1);
        _history.Add(new HistoryEntry(item));
        if (_history.Count > MaxHistory) _history.RemoveAt(0);
        _historyIndex = _history.Count - 1;
        UpdateHistoryButtons();
        Load(item, 0);
    }

    public void GoBack() => MoveInHistory(-1);

    public void GoForward() => MoveInHistory(+1);

    private void MoveInHistory(int step)
    {
        var target = _historyIndex + step;
        if (target < 0 || target >= _history.Count) return;
        RememberScroll();
        _historyIndex = target;
        UpdateHistoryButtons();
        var entry = _history[target];
        Load(entry.Item, entry.ScrollOffset);
    }

    /// <summary>Forgets the history; called when the panel is closed.</summary>
    public void Clear()
    {
        _loadCts?.Cancel();
        SetItem(null);
        ThemeSongs.Stop();
        _history.Clear();
        _historyIndex = -1;
        UpdateHistoryButtons();
    }

    private void RememberScroll()
    {
        if (_historyIndex >= 0 && ContentScroller.Visibility == Visibility.Visible)
            _history[_historyIndex].ScrollOffset = ContentScroller.VerticalOffset;
    }

    private void UpdateHistoryButtons()
    {
        HistoryButtons.Visibility = Ui.VisibleIf(_history.Count > 1);
        BackButton.IsEnabled = CanGoBack;
        ForwardButton.IsEnabled = CanGoForward;
    }

    private static bool SameTitle(MediaItem a, MediaItem b) => a.Id == b.Id && a.Kind == b.Kind;

    private void Back_Click(object sender, RoutedEventArgs e) => GoBack();

    private void Forward_Click(object sender, RoutedEventArgs e) => GoForward();

    // ---- Loading ----

    private void SetItem(MediaItem? item)
    {
        if (_item != item && _item is not null) _item.IsOpen = false;
        _item = item;
        if (item is null) return;
        item.IsOpen = true;
        LastShown = item;
    }

    private async void Load(MediaItem item, double scrollOffset)
    {
        if (_item is null || !SameTitle(_item, item)) ThemeSongs.Stop();
        SetItem(item);
        _loadCts?.Cancel();
        var cts = _loadCts = new CancellationTokenSource();

        TitleText.Text = item.Title;
        ContentScroller.Visibility = Visibility.Collapsed;
        ErrorPanel.Visibility = Visibility.Collapsed;
        LoadingRing.IsActive = false;
        // Saving always sends status, progress and score, so the form stays off until it shows what MAL has
        // now. Otherwise an old saved copy could undo changes made on the website.
        MyListForm.IsEnabled = false;
        var showingSaved = false;
        DateTime? savedAt = null;
        SavedCopyText.Visibility = Visibility.Collapsed;

        try
        {
            var cache = AppServices.Cache;
            var cacheKey = MediaActions.DetailsKey(item);
            MediaBase? saved;
            if (item.IsAnime)
            {
                var copy = await cache.ReadAsync<Anime>(cacheKey);
                (saved, savedAt) = (copy?.Data, copy?.SavedAt);
            }
            else
            {
                var copy = await cache.ReadAsync<Manga>(cacheKey);
                (saved, savedAt) = (copy?.Data, copy?.SavedAt);
            }
            var refreshExtras = await ShowSavedExtrasAsync(item, cts.Token);
            if (cts.IsCancellationRequested) return;
            _ = refreshExtras(); // alongside the rest, which doesn't need to wait for it
            if (saved is not null)
            {
                _extras = saved is Anime savedAnime
                    ? ListEntryExtras.From(savedAnime.MyListStatus)
                    : ListEntryExtras.From(((Manga)saved).MyListStatus);
                Populate(saved);
                ShowContent(scrollOffset);
                showingSaved = true;
            }
            LoadingRing.IsActive = !showingSaved;

            var api = AppServices.RequireApi();
            var stamp = AppServices.Store.EditStamp;
            var generation = cache.Generation;
            MediaBase media;
            MediaItem storeItem;
            bool statusChanged;
            if (item.IsAnime)
            {
                var anime = await api.GetAnimeDetailsAsync(item.Id, cts.Token);
                if (cts.IsCancellationRequested) return;
                _ = cache.Write(cacheKey, anime, generation);
                (storeItem, statusChanged) = AppServices.Store.Upsert(anime, anime.MyListStatus, stamp);
                _extras = ListEntryExtras.From(anime.MyListStatus);
                media = anime;
            }
            else
            {
                var manga = await api.GetMangaDetailsAsync(item.Id, cts.Token);
                if (cts.IsCancellationRequested) return;
                _ = cache.Write(cacheKey, manga, generation);
                (storeItem, statusChanged) = AppServices.Store.Upsert(manga, manga.MyListStatus, stamp);
                _extras = ListEntryExtras.From(manga.MyListStatus);
                media = manga;
            }

            SetItem(storeItem);
            if (_historyIndex >= 0 && SameTitle(_history[_historyIndex].Item, storeItem))
                _history[_historyIndex].Item = storeItem;
            if (statusChanged) AppServices.Store.NotifyListChanged();

            Populate(media);
            MyListForm.IsEnabled = true;
            if (!showingSaved) ShowContent(scrollOffset);
        }
        catch (Exception e) when (!cts.IsCancellationRequested && showingSaved)
        {
            SaveStatusText.Text = "Can't edit right now";
            SavedCopyText.Text = $"Saved copy from {Ui.When(savedAt!.Value.ToLocalTime())}";
            SavedCopyText.Visibility = Visibility.Visible;
            MainWindow.Instance.HandleError(e, $"Couldn't refresh {item.Title}. Open it again to retry");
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

    /// <summary>Loads the open title again if it's only a saved copy, or couldn't be loaded at all.</summary>
    public void ReloadIfNotCurrent()
    {
        if (_item is not null && !LoadingRing.IsActive && !MyListForm.IsEnabled)
            Load(_item, ContentScroller.VerticalOffset);
    }

    private void ShowContent(double scrollOffset)
    {
        ContentScroller.Visibility = Visibility.Visible;
        if (scrollOffset > 0) ContentScroller.UpdateLayout(); // measure the new content so the offset isn't clamped
        ContentScroller.ChangeView(null, scrollOffset, null, disableAnimation: true);
    }

    // ---- Details ----

    private void Populate(MediaBase m)
    {
        TitleText.Text = m.Title;
        var picture = m.MainPicture?.Large ?? m.MainPicture?.Medium;
        PosterImage.SetUri(Poster, picture is null ? null : new Uri(picture));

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

        _anime = m as Anime;
        ShowThemeSongs();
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

    /// <summary>Related anime and manga together, kept in relation order ("Sequel"s next to each other, …).</summary>
    private void PopulateRelated(MediaBase m)
    {
        var related = (m.RelatedAnime ?? [])
            .Select(r => (Relation: Relation(r.RelationTypeFormatted, r.RelationType), Item: AppServices.Store.GetOrCreate(r.Node)))
            .Concat((m.RelatedManga ?? [])
                .Select(r => (Relation: Relation(r.RelationTypeFormatted, r.RelationType), Item: AppServices.Store.GetOrCreate(r.Node))));

        RelatedStrip.SetItems(related
            .GroupBy(r => r.Relation)
            .SelectMany(group => group)
            // Say "· Manga" / "· Anime" when the card leads to the other kind.
            .Select(r => new StripEntry(r.Item, r.Item.Kind == _item!.Kind ? r.Relation : $"{r.Relation} · {r.Item.Kind}")));
        RelatedSection.Visibility = Ui.VisibleIf(RelatedStrip.Count > 0);
    }

    private static string Relation(string? formatted, string? raw) => formatted ?? Formatting.Humanize(raw);

    private void PopulateRecommendations(MediaBase m)
    {
        var recs = m switch
        {
            Anime a => (a.Recommendations ?? []).Select(r => (Item: AppServices.Store.GetOrCreate(r.Node), r.NumRecommendations)),
            Manga g => (g.Recommendations ?? []).Select(r => (Item: AppServices.Store.GetOrCreate(r.Node), r.NumRecommendations)),
            _ => [],
        };

        RecommendationsStrip.SetItems(recs.Select(r =>
            new StripEntry(r.Item, r.NumRecommendations == 1 ? "1 user" : $"{r.NumRecommendations} users")));
        RecommendationsSection.Visibility = Ui.VisibleIf(RecommendationsStrip.Count > 0);
    }

    private void Strip_ItemInvoked(object? sender, MediaItem item) => Show(item);

    // ---- Characters, streaming links and playable songs, which come from other services than MAL ----

    private static readonly TimeSpan ExtrasMaxAge = TimeSpan.FromDays(1);

    private Anime? _anime;
    private List<PlayableTheme>? _themes;
    private bool _themesFailed;

    /// <summary>
    /// Shows the saved copies (or clears the previous title's), and gives a function that downloads the ones that
    /// are missing or over a day old. One not working only affects its own section.
    /// </summary>
    private async Task<Func<Task>> ShowSavedExtrasAsync(MediaItem item, CancellationToken ct)
    {
        var characters = PrepareAsync("characters", item, ct,
            token => AppServices.Tenrai.GetCharactersAsync(item.Kind, item.Id, token),
            (list, failed) => Characters.Show(list, failed, item));
        if (!item.IsAnime)
        {
            var refreshCharacters = await characters;
            if (!ct.IsCancellationRequested)
            {
                ShowStreamingLinks(null);
                (_themes, _themesFailed) = (null, false);
            }
            return refreshCharacters;
        }

        var refreshes = await Task.WhenAll(
            characters,
            PrepareAsync("streaming", item, ct,
                token => AppServices.AniList.GetStreamingLinksAsync(item.Id, token),
                (links, _) => ShowStreamingLinks(links)),
            PrepareAsync("themes", item, ct,
                token => AppServices.AnimeThemes.GetThemesAsync(item.Id, token),
                (themes, failed) =>
                {
                    (_themes, _themesFailed) = (themes, failed);
                    ShowThemeSongs();
                }));
        return () => Task.WhenAll(refreshes.Select(refresh => refresh()));
    }

    /// <param name="show">Gets the data (null if there's none yet), and whether downloading it failed.</param>
    private static async Task<Func<Task>> PrepareAsync<T>(
        string folder, MediaItem item, CancellationToken ct, Func<CancellationToken, Task<T>> download, Action<T?, bool> show)
        where T : class
    {
        var cache = AppServices.Cache;
        var key = $"{folder}/{(item.IsAnime ? "anime" : "manga")}-{item.Id}";
        var saved = await cache.ReadAsync<T>(key);
        if (!ct.IsCancellationRequested) show(saved?.Data, false);

        return async () =>
        {
            if (saved?.IsYoungerThan(ExtrasMaxAge) == true) return;
            var generation = cache.Generation;
            try
            {
                var data = await download(ct);
                _ = cache.Write(key, data, generation);
                if (!ct.IsCancellationRequested) show(data, false);
            }
            catch (Exception)
            {
                // Including unexpected answers: these are extras, so they shouldn't get in the way of the rest.
                if (!ct.IsCancellationRequested && saved is null) show(null, true);
            }
        };
    }

    private void ShowThemeSongs() =>
        ThemeSongs.Show(_anime is null || _item?.Id != _anime.Id ? [] : ThemeSong.Combine(_anime, _themes ?? []), _themesFailed);

    private void ShowStreamingLinks(List<StreamingLink>? links)
    {
        StreamingText.Inlines.Clear();
        foreach (var link in links ?? [])
        {
            if (StreamingText.Inlines.Count > 0) StreamingText.Inlines.Add(new Run { Text = "  ·  " });
            var hyperlink = new Hyperlink { NavigateUri = new Uri(link.Url), UnderlineStyle = UnderlineStyle.None };
            hyperlink.Inlines.Add(new Run { Text = link.Name.Replace(' ', '\u00A0') }); // don't break inside a name
            StreamingText.Inlines.Add(hyperlink);
        }
        StreamingSection.Visibility = Ui.VisibleIf(links is { Count: > 0 });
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
            // A Grid adds RowSpacing even above an empty row, so only space the rows when Volumes is shown.
            ProgressGrid.RowSpacing = item.IsAnime ? 0 : 12;
            VolumesBox.Maximum = item.NumVolumes > 0 ? item.NumVolumes : double.MaxValue;
            VolumesBox.Value = item.MyVolumes;
            TotalVolumesText.Text = $"of {(item.NumVolumes > 0 ? item.NumVolumes : "?")}";

            ScoreBox.SelectedIndex = item.MyScore;
            RepeatingBox.Content = item.IsAnime ? "Rewatching" : "Rereading";
            RepeatingBox.IsChecked = item.IsRepeating;
            UpdateRepeatingVisibility();

            // More options
            SetDate(StartDatePicker, _extras.StartDate);
            SetDate(FinishDatePicker, _extras.FinishDate);
            _startDateEdited = _finishDateEdited = false;
            UpdateClearLinks();
            TagsBox.Text = string.Join(", ", _extras.Tags);
            PriorityBox.SelectedIndex = Math.Clamp(_extras.Priority, 0, 2);
            TimesRepeatedBox.Header = item.IsAnime ? "Times rewatched" : "Times reread";
            TimesRepeatedBox.Value = _extras.TimesRepeated;
            RepeatValueBox.Header = item.IsAnime ? "Rewatch value" : "Reread value";
            RepeatValueBox.SelectedIndex = Math.Clamp(_extras.RepeatValue, 0, 5);
            CommentsBox.Text = _extras.Comments;

            SaveButton.Content = item.IsOnList ? "Save" : "Add to list";
            SaveButton.IsEnabled = !item.IsOnList;
            RemoveButton.Visibility = Ui.VisibleIf(item.IsOnList);
            SaveStatusText.Text = "";
            _dirty = false;
        }
        finally
        {
            _populating = false;
        }
    }

    private const string NoDateText = "Not set";

    /// <summary>MAL dates are "yyyy-MM-dd", but can be partial ("2020-05" or "2020") if entered that way on the website.</summary>
    private static void SetDate(CalendarDatePicker picker, string? value)
    {
        if (DateTime.TryParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var date))
        {
            picker.Date = date;
            picker.PlaceholderText = NoDateText;
        }
        else
        {
            picker.Date = null;
            // Show a partial date as-is; it's only overwritten if you pick a new one.
            picker.PlaceholderText = string.IsNullOrEmpty(value) ? NoDateText : value;
        }
    }

    /// <summary>A picker "has a date" if one is picked, or if it's showing a partial date from the website.</summary>
    private static bool HasDate(CalendarDatePicker picker) =>
        picker.Date is not null || picker.PlaceholderText != NoDateText;

    /// <summary>
    /// Only show "Clear" under a date when there's something to clear. The link is made invisible rather than
    /// collapsed, so its space stays reserved and nothing below jumps when it appears or disappears
    /// (like CSS visibility: hidden vs display: none).
    /// </summary>
    private void UpdateClearLinks()
    {
        ShowClearLink(StartClearLink, HasDate(StartDatePicker));
        ShowClearLink(FinishClearLink, HasDate(FinishDatePicker));
    }

    private static void ShowClearLink(HyperlinkButton link, bool show)
    {
        link.Opacity = show ? 1 : 0;
        link.IsHitTestVisible = show; // can't be clicked while hidden
        link.IsTabStop = show;        // or reached with Tab
        // Once it stops receiving mouse events it never hears "pointer left", so it would keep its hover
        // look (still there when it reappears). Put it back to its normal look ourselves.
        VisualStateManager.GoToState(link, "Normal", useTransitions: false);
    }

    private static string FormatDate(DateTimeOffset? date) =>
        date?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) ?? "";

    /// <summary>"a, b ,,c" → "a,b,c" (the format MAL expects).</summary>
    private static string NormalizeTags(string text) =>
        string.Join(",", text.Split(',').Select(t => t.Trim()).Where(t => t.Length > 0));

    /// <summary>The text box uses "\r" for new lines; MAL uses "\n".</summary>
    private static string NormalizeNewLines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    private string? SelectedStatus => (StatusBox.SelectedItem as ComboBoxItem)?.Tag as string;

    private static int ValueOf(NumberBox box) => double.IsNaN(box.Value) ? 0 : (int)box.Value;

    private void MarkDirty()
    {
        _dirty = true;
        SaveButton.IsEnabled = true;
        SaveStatusText.Text = _item?.IsOnList == true ? "Unsaved changes" : "";
    }

    private void StatusBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_populating || _item is null) return;
        // Marking as completed fills in all episodes/chapters/volumes, like the website does.
        if (SelectedStatus == Statuses.Completed)
            FillToTotals();
        UpdateRepeatingVisibility();
        MarkDirty();
    }

    /// <summary>The website only offers Re-watching/Re-reading for completed entries (kept visible if already ticked).</summary>
    private void UpdateRepeatingVisibility() =>
        RepeatingBox.Visibility = Ui.VisibleIf(SelectedStatus == Statuses.Completed || RepeatingBox.IsChecked == true);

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

    // ---- Dates layout ----

    /// <summary>Narrowest a date picker should get before the two dates stack instead of sharing a row.</summary>
    private const double MinDatePickerWidth = 150;

    private void DatesGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width != e.PreviousSize.Width) UpdateDatesLayout(e.NewSize.Width);
    }

    /// <summary>
    /// Puts start and finish date side by side when both fit, otherwise one per row at full width.
    /// (Like CSS flex-wrap, but decided by the panel's own width, which changes when you drag it.)
    /// </summary>
    private void UpdateDatesLayout(double width)
    {
        // One date needs: picker + "Today" button, plus the 4px gap between them. ("Clear" sits underneath.)
        var oneDate = MinDatePickerWidth + StartTodayButton.ActualWidth + 4;
        var sideBySide = width >= oneDate * 2 + DatesGrid.ColumnSpacing;

        Grid.SetColumnSpan(StartDateGroup, sideBySide ? 1 : 2);
        Grid.SetColumnSpan(FinishDateGroup, sideBySide ? 1 : 2);
        Grid.SetColumn(FinishDateGroup, sideBySide ? 1 : 0);
        Grid.SetRow(FinishDateGroup, sideBySide ? 0 : 1);
        // Only add a gap between rows when there are two rows.
        DatesGrid.RowSpacing = sideBySide ? 0 : 12;
    }

    // ---- More options ----

    private void DatePicker_DateChanged(CalendarDatePicker sender, CalendarDatePickerDateChangedEventArgs args)
    {
        UpdateClearLinks();
        if (_populating) return;
        if (sender == StartDatePicker) _startDateEdited = true;
        else _finishDateEdited = true;
        MarkDirty();
    }

    private void StartToday_Click(object sender, RoutedEventArgs e) => StartDatePicker.Date = DateTimeOffset.Now.Date;

    private void FinishToday_Click(object sender, RoutedEventArgs e) => FinishDatePicker.Date = DateTimeOffset.Now.Date;

    private void StartClear_Click(object sender, RoutedEventArgs e) => ClearDate(StartDatePicker, ref _startDateEdited);

    private void FinishClear_Click(object sender, RoutedEventArgs e) => ClearDate(FinishDatePicker, ref _finishDateEdited);

    private void ClearDate(CalendarDatePicker picker, ref bool edited)
    {
        // Setting Date to null doesn't fire DateChanged when it's already empty (e.g. a partial date), so mark it here.
        picker.Date = null;
        picker.PlaceholderText = NoDateText;
        edited = true;
        UpdateClearLinks();
        MarkDirty();
    }

    private void TextField_TextChanged(object sender, TextChangedEventArgs e)
    {
        // TextChanged arrives after LoadMyListControls has finished (WinUI raises it later), so the
        // _populating flag can't be relied on here. Compare with the loaded values instead.
        if (_populating) return;
        var changed = NormalizeTags(TagsBox.Text) != string.Join(",", _extras.Tags) ||
                      NormalizeNewLines(CommentsBox.Text) != NormalizeNewLines(_extras.Comments);
        if (changed) MarkDirty();
    }

    private void Field_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_populating) MarkDirty();
    }

    private void TimesRepeatedBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (!_populating) MarkDirty();
    }

    private void MoreOptions_Expanding(Expander sender, ExpanderExpandingEventArgs args) => SaveMoreOptionsState(true);

    private void MoreOptions_Collapsed(Expander sender, ExpanderCollapsedEventArgs args) => SaveMoreOptionsState(false);

    private static void SaveMoreOptionsState(bool expanded)
    {
        if (AppSettings.Current.DetailsMoreOptionsExpanded == expanded) return;
        AppSettings.Current.DetailsMoreOptionsExpanded = expanded;
        AppSettings.Current.Save();
    }

    /// <summary>Only the "More options" fields that differ from what MAL has, so untouched fields stay exactly as they were.</summary>
    private ListChange ChangedExtras(ListChange change)
    {
        var tags = NormalizeTags(TagsBox.Text);
        var comments = NormalizeNewLines(CommentsBox.Text);
        var priority = Math.Max(0, PriorityBox.SelectedIndex);
        var timesRepeated = ValueOf(TimesRepeatedBox);
        var repeatValue = Math.Max(0, RepeatValueBox.SelectedIndex);

        return change with
        {
            StartDate = _startDateEdited ? FormatDate(StartDatePicker.Date) : null,
            FinishDate = _finishDateEdited ? FormatDate(FinishDatePicker.Date) : null,
            Tags = tags != string.Join(",", _extras.Tags) ? tags : null,
            Comments = comments != NormalizeNewLines(_extras.Comments) ? comments : null,
            Priority = priority != _extras.Priority ? priority : null,
            TimesRepeated = timesRepeated != _extras.TimesRepeated ? timesRepeated : null,
            RepeatValue = repeatValue != _extras.RepeatValue ? repeatValue : null,
        };
    }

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
        UpdateRepeatingVisibility();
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
        change = ChangedExtras(change);

        _saving = true;
        SaveButton.IsEnabled = false;
        SaveStatusText.Text = "Saving…";
        try
        {
            var savedExtras = await MediaActions.SaveAsync(item, change);
            _saving = false;
            if (_item == item)
            {
                _extras = savedExtras;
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
            MainWindow.Instance.HandleError(ex, $"Couldn't save {item.Title}", isEdit: true);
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
            if (_item == item)
            {
                _extras = ListEntryExtras.Empty;
                LoadMyListControls();
            }
        }
        catch (Exception ex)
        {
            MainWindow.Instance.HandleError(ex, $"Couldn't remove {item.Title}", isEdit: true);
        }
    }

    private void Retry_Click(object sender, RoutedEventArgs e)
    {
        if (_item is not null) Load(_item, 0);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);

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
