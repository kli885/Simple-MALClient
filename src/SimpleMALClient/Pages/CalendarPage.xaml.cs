using System.Globalization;
using SimpleMALClient.Controls;
using SimpleMALClient.Core;
using SimpleMALClient.Core.Api;
using SimpleMALClient.Core.Models;
using SimpleMALClient.Services;
using SimpleMALClient.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;

namespace SimpleMALClient.Pages;

/// <summary>
/// A week of airing anime laid out like animeschedule.net. Days, times and episode numbers come from
/// AniList's airing schedule; everything else (your list, statuses, the details panel) is MyAnimeList.
/// If AniList can't be reached it falls back to MAL's weekly broadcast slots with estimated episodes.
/// </summary>
public sealed partial class CalendarPage : Page, IRefreshable
{
    private const double MinDayWidth = 120;
    private const int MaxUnscheduled = 100;
    private const int StreamChipsPerRow = 4;

    private bool _syncingChips;
    private int _loadVersion;
    private bool _loaded;
    private DateTime? _updatedAt; // when what's showing was downloaded

    // What the current view was built from.
    private DateTime _weekStart;
    // Weeks forward (+) or back (-) from this one. Remembered while the app is open, like the details panel.
    private static int _weekOffset;
    private List<MediaItem>? _allAiring;          // MAL: everything it lists as airing (All airing tab)
    private List<AiringEpisode>? _schedule;       // AniList: this week's episodes (null = couldn't load)

    public CalendarPage()
    {
        InitializeComponent();
    }

    /// <summary>Below this width the buttons beside the text at the top would squeeze it into a narrow column.</summary>
    private const double OneRowWidth = 700;
    /// <summary>Below this width the buttons don't fit next to each other either, so Filters goes under the others.</summary>
    private const double ButtonsRowWidth = 370;

    private void Page_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < OneRowWidth;
        Grid.SetColumnSpan(HeaderTexts, narrow ? 2 : 1);
        Grid.SetRow(HeaderButtons, narrow ? 1 : 0);
        Grid.SetColumn(HeaderButtons, narrow ? 0 : 1);
        Grid.SetColumnSpan(HeaderButtons, narrow ? 2 : 1);
        HeaderButtons.Margin = new Thickness(0, narrow ? 10 : 0, 0, 0);

        var veryNarrow = e.NewSize.Width < ButtonsRowWidth;
        HeaderButtons.Orientation = veryNarrow ? Orientation.Vertical : Orientation.Horizontal;
        HeaderButtons.Spacing = veryNarrow ? 6 : 12;
        ThisWeekButton.MinWidth = veryNarrow ? 100 : 120;
    }

    /// <summary>
    /// A ScrollViewer that can scroll sideways lets its content be as wide as it likes (like a flex item
    /// with white-space: nowrap), so each day column would grow to fit its longest title on one line and
    /// push the other days off-screen. Pinning the content to the visible width makes the seven days
    /// share it and long titles wrap; it only scrolls sideways when the window is too narrow for them.
    /// </summary>
    private void Scroller_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var visible = e.NewSize.Width - Scroller.Padding.Left - Scroller.Padding.Right;
        var minimum = 7 * MinDayWidth + 6 * DaysGrid.ColumnSpacing;
        ContentPanel.Width = Math.Max(visible, minimum);
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        SyncFilterPanel();
        AppServices.Store.ListChanged += Store_ListChanged;
        _ = LoadAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        AppServices.Store.ListChanged -= Store_ListChanged;
        _loadVersion++;
    }

    // A title was added, removed or moved between statuses (e.g. from the details panel): redraw.
    private void Store_ListChanged(object? sender, EventArgs e)
    {
        if (_loaded) Build();
    }

    /// <summary>The first of the 7 days shown, per the "Week starts on" setting and the week buttons.</summary>
    private static DateTime WeekStart()
    {
        var today = DateTime.Today;
        var thisWeek = AppSettings.Current.CalendarWeekStart switch
        {
            "sunday" => today.AddDays(-(int)today.DayOfWeek),
            "today" => today,
            _ => today.AddDays(-(((int)today.DayOfWeek + 6) % 7)),
        };
        return thisWeek.AddDays(7 * _weekOffset);
    }

    private void PreviousWeek_Click(object sender, RoutedEventArgs e) => ChangeWeek(_weekOffset - 1);
    private void NextWeek_Click(object sender, RoutedEventArgs e) => ChangeWeek(_weekOffset + 1);
    private void ThisWeek_Click(object sender, RoutedEventArgs e) => ChangeWeek(0);

    private void ChangeWeek(int offset)
    {
        if (offset == _weekOffset) return;
        _weekOffset = offset;
        _ = LoadAsync();
    }

    /// <summary>"Dec 21 – 27", or "Dec 28 – Jan 3" across a month end.</summary>
    private static string DateRange(DateTime first)
    {
        var last = first.AddDays(6);
        return first.Month == last.Month ? $"{first:MMM d} – {last:%d}" : $"{first:MMM d} – {last:MMM d}";
    }

    private void SyncWeekButtons()
    {
        WeekLabel.Text = _weekOffset switch
        {
            0 => "This week",
            1 => "Next week",
            -1 => "Last week",
            _ => DateRange(_weekStart),
        };
        ToolTipService.SetToolTip(ThisWeekButton, _weekOffset == 0 ? DateRange(_weekStart) : $"{DateRange(_weekStart)}. Click to go back to this week");
    }

    /// <summary>"this week", or "that week" when another week is shown.</summary>
    private static string TheWeek => _weekOffset == 0 ? "this week" : "that week";

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    public Task RefreshAsync() => LoadAsync(refresh: true);

    /// <param name="refresh">Download everything again rather than reusing the last hour's copy.</param>
    private async Task LoadAsync(bool refresh = false)
    {
        var version = ++_loadVersion;
        // Refreshing the week that's showing leaves it up meanwhile, and if the download fails.
        var keepShowing = refresh && _loaded && WeekStart() == _weekStart;
        if (!keepShowing)
        {
            _loaded = false;
            _updatedAt = null;
            UpdateAge();
            _weekStart = WeekStart();
            SyncWeekButtons();
            Clear();
        }
        RefreshButton.IsEnabled = false;
        EmptyText.Visibility = Visibility.Collapsed;
        LoadingRing.IsActive = refresh;
        try
        {
            var generation = AppServices.Cache.Generation;

            // Show the saved copy straight away. If it's recent, that's all; otherwise refresh it.
            if (!keepShowing)
            {
                var saved = await AppServices.Store.GetSavedWeekAsync(_weekStart);
                if (version != _loadVersion) return;
                if (saved is not null)
                {
                    Show(saved.Airing, saved.Episodes);
                    keepShowing = true;
                    _updatedAt = saved.At;
                    UpdateAge();
                    if (saved.IsRecent && !refresh)
                    {
                        // Your list may still be an old copy; when it arrives, ListChanged redraws the badges.
                        await AppServices.Store.LoadMyListAsync(MediaKind.Anime, force: false);
                        return;
                    }
                }
            }
            LoadingRing.IsActive = refresh || !keepShowing;

            // Start the AniList download first so it runs alongside MAL's.
            var schedule = AppServices.Store.LoadAiringScheduleAsync(_weekStart, refresh);

            // Your list is needed for the status badge on every tile.
            await AppServices.Store.LoadMyListAsync(MediaKind.Anime, force: refresh);
            var allAiring = await AppServices.Store.LoadAllAiringAsync(refresh);

            List<AiringEpisode>? episodes;
            var scheduleLoaded = false;
            try
            {
                episodes = await schedule;
                scheduleLoaded = true;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                // Keep this week's schedule if it's already showing, else fall back to MAL's broadcast times.
                episodes = keepShowing ? _schedule : null;
            }

            // AniList shows MAL doesn't list as airing (a finale MAL already marks finished, say) would
            // otherwise get AniList's poster and title. Fetch those few from MAL so tiles match the details panel.
            if (episodes is not null)
            {
                var shown = episodes.Where(e => AdultAllowed || !e.Media.IsAdult).ToList();
                await AppServices.Store.FillAnimeFromMalAsync(shown.Select(e => e.Media.IdMal).OfType<int>());
                // Split-cour shows: AniList's episode 13 may be MAL's next entry (its "Part 2").
                await AppServices.Store.LoadSplitCoursAsync(shown
                    .Where(e => e.Media.IdMal is not null)
                    .Select(e => (e.Media.IdMal!.Value, e.Episode))
                    .ToList());
            }

            if (version != _loadVersion) return;
            if (scheduleLoaded)
                _updatedAt = AppServices.Store.SaveWeek(_weekStart, allAiring, episodes!, generation);
            else if (episodes is null)
                _updatedAt = DateTime.Now; // MAL's broadcast times. (Otherwise it's still the older schedule.)
            Show(allAiring, episodes);
        }
        catch (Exception ex)
        {
            if (version == _loadVersion)
            {
                if (!keepShowing)
                {
                    EmptyText.Text = "Couldn't load the airing schedule.";
                    EmptyText.Visibility = Visibility.Visible;
                }
                MainWindow.Instance.HandleError(ex, "Couldn't load the airing schedule");
            }
        }
        finally
        {
            if (version == _loadVersion)
            {
                LoadingRing.IsActive = false;
                RefreshButton.IsEnabled = true;
                UpdateAge();
            }
        }
    }

    public void UpdateAge() => UpdatedText.Text = Ui.LastUpdated(_updatedAt);

    private void Show(List<MediaItem> airing, List<AiringEpisode>? schedule)
    {
        _allAiring = airing;
        _schedule = schedule;
        BuildStreamChips();
        _loaded = true;
        Build();
    }

    private void Clear()
    {
        DaysGrid.Children.Clear();
        DaysGrid.ColumnDefinitions.Clear();
        DaysGrid.RowDefinitions.Clear();
        UnscheduledSection.Visibility = Visibility.Collapsed;
        UnscheduledStrip.SetItems([]);
    }

    private void Build()
    {
        var firstDay = _weekStart;
        var fromAniList = _schedule is not null;

        // Everything MAL lists as airing (for the bottom row, and the fallback if AniList is down).
        var malAiring = _allAiring ?? [];

        List<Entry> entries;
        List<MediaItem> unscheduled;
        if (_schedule is { } schedule)
        {
            // One tile per show per day; two episodes the same day (a double bill) share a tile. Episodes are
            // first moved onto the MAL entry they belong to (split cours), so a tile is one MAL entry.
            entries = schedule
                .Select(e => new Episode(e, e.Media.IdMal is int malId
                    ? AppServices.Store.ResolveSplitCour(malId, e.Episode)
                    : null))
                .GroupBy(e => (e.Mal?.MalId ?? -e.AniList.Media.Id, e.AniList.AiringTime.ToLocalTime().Date))
                .Select(g => Entry.FromAniList(g.OrderBy(e => e.AniList.AiringAt).ToList()))
                .ToList();
            var scheduled = entries.Where(e => e.Item is not null).Select(e => e.Item!.Id).ToHashSet();
            unscheduled = malAiring.Where(i => !scheduled.Contains(i.Id)).ToList();
        }
        else
        {
            entries = [];
            foreach (var item in malAiring)
            {
                if (Formatting.BroadcastLocal(item.Broadcast) is not { } slot) continue;
                var date = Enumerable.Range(0, 7).Select(n => firstDay.AddDays(n)).First(d => d.DayOfWeek == slot.Day);
                entries.Add(Entry.FromMal(item, date, slot.Time));
            }
            unscheduled = malAiring.Where(i => Formatting.BroadcastLocal(i.Broadcast) is null).ToList();
        }

        entries = entries.Where(PassesFilters).ToList();
        unscheduled = unscheduled.Where(i => PassesFilters(Entry.FromMal(i, firstDay, null))).ToList();

        SubtitleText.Text = Subtitle(fromAniList);
        Clear();

        if (entries.Count == 0 && unscheduled.Count == 0)
        {
            EmptyText.Text = malAiring.Count > 0 || _schedule is { Count: > 0 }
                ? "Nothing airing matches your filters."
                : $"Nothing is listed as airing {TheWeek}.";
            EmptyText.Visibility = Visibility.Visible;
            return;
        }
        EmptyText.Visibility = Visibility.Collapsed;

        // The week (Monday to Sunday by default, like animeschedule.net), with today highlighted.
        DaysGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        DaysGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < 7; i++)
        {
            var date = firstDay.AddDays(i);
            DaysGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = MinDayWidth });

            var header = DayHeader(date, date == DateTime.Today);
            Grid.SetColumn(header, i);
            DaysGrid.Children.Add(header);

            var column = new StackPanel { Spacing = 2, Margin = new Thickness(0, 2, 0, 0) };
            foreach (var entry in Sort(entries.Where(e => e.Airs.Date == date)))
                column.Children.Add(Tile(entry));
            Grid.SetColumn(column, i);
            Grid.SetRow(column, 1);
            DaysGrid.Children.Add(column);
        }

        if (unscheduled.Count > 0)
        {
            // The strip draws every poster up front (it doesn't virtualize), and around 250 of them in one row
            // made WinUI crash outright. Nobody scrolls that far sideways anyway, so show the most popular.
            var shown = unscheduled.OrderByDescending(i => i.Members).Take(MaxUnscheduled).ToList();
            var sorted = AppSettings.Current.CalendarSort == "title"
                ? shown.OrderBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase).ToList()
                : shown;

            UnscheduledHeader.Text = fromAniList
                ? $"Not on {TheWeek}'s schedule ({unscheduled.Count})"
                : $"No set broadcast time ({unscheduled.Count})";
            UnscheduledNote.Text = (fromAniList
                ? $"MyAnimeList lists these as airing, but AniList has no episode for them {TheWeek}: " +
                  "streaming releases that come out all at once, irregular shows, or a week off."
                : "Mostly streaming releases (ONAs). MyAnimeList doesn't list a day or time for these.")
                + (unscheduled.Count > shown.Count ? $" Showing the {shown.Count} most popular; use Filters to narrow it down." : "");
            UnscheduledStrip.SetItems(sorted.Select(i => new StripEntry(i, Caption(i))));
            UnscheduledSection.Visibility = Visibility.Visible;
        }
    }

    private static string Subtitle(bool fromAniList)
    {
        var zone = TimeZoneInfo.Local.IsDaylightSavingTime(DateTime.Now)
            ? TimeZoneInfo.Local.DaylightName
            : TimeZoneInfo.Local.StandardName;
        var source = fromAniList
            ? "Schedule from AniList."
            : "AniList couldn't be reached, so these are MyAnimeList's broadcast times and episode numbers are estimates.";
        var when = _weekOffset == 0 ? "this week" : DateRange(WeekStart());
        return $"Everything airing {when}. All times in your time zone ({zone}). {source}";
    }

    private void UnscheduledStrip_ItemInvoked(object? sender, MediaItem item)
    {
        MainWindow.Instance.ShowDetails(item);
        UpdateLayout(); // the details panel may just have taken some of the calendar's room
        UnscheduledStrip.BringIntoView(item);
    }

    // ---- One tile's worth of data ----

    /// <summary>A show airing on one day: from AniList (exact) or, as a fallback, MAL's broadcast slot.</summary>
    /// <summary>One AniList episode, and the MAL entry and episode number it maps to (null without a MAL id).</summary>
    private sealed record Episode(AiringEpisode AniList, (int MalId, int Episode)? Mal)
    {
        public int Number => Mal?.Episode ?? AniList.Episode;
    }

    private sealed class Entry
    {
        /// <summary>The MAL title. Null when AniList doesn't know the show's MAL ID.</summary>
        public MediaItem? Item { get; init; }
        public AniListMedia? AniList { get; init; }
        public string Title { get; init; } = "";
        public string? EnglishTitle { get; init; }
        public Uri? ImageUri { get; init; }
        /// <summary>Local date and time it airs.</summary>
        public DateTime Airs { get; init; }
        public bool HasTime { get; init; }
        /// <summary>"Ep 12", or "Ep 11–12" for a double bill.</summary>
        public string? Episode { get; init; }
        public bool EpisodeEstimated { get; init; }
        public int Popularity { get; init; }
        /// <summary>tv, tv_short, ona, ova, special, movie, music</summary>
        public string TypeKey { get; init; } = "";
        public bool IsChinese { get; init; }
        /// <summary>AniList's adult flag, or MAL's Rx rating.</summary>
        public bool IsAdult { get; init; }
        public IReadOnlyList<string> Streams { get; init; } = [];

        public static Entry FromAniList(IReadOnlyList<Episode> sameDay)
        {
            var media = sameDay[0].AniList.Media;
            MediaItem? item = null;
            if (sameDay[0].Mal is { } mal && mal.MalId != media.IdMal)
            {
                // A later cour of a split-cour show: MAL's own entry for it, already loaded from MAL.
                item = AppServices.Store.GetOrCreate(new Anime { Id = mal.MalId });
            }
            else if (media.IdMal is int malId)
            {
                // Titles already on your list or in MAL's airing list keep their MAL data; others are
                // created from AniList's, enough for the tile and for the details panel to load the rest.
                var cover = media.CoverImage?.Large;
                item = AppServices.Store.GetOrCreate(new Anime
                {
                    Id = malId,
                    Title = media.Title.Romaji ?? media.Title.English ?? "",
                    AlternativeTitles = new AlternativeTitles { En = media.Title.English },
                    MainPicture = cover is null ? null : new Picture { Large = cover },
                    MediaType = MalMediaType(media.Format),
                    NumEpisodes = media.Episodes,
                });
            }

            var first = sameDay.Min(e => e.Number);
            var last = sameDay.Max(e => e.Number);
            // "F" marks the last episode. The two sites sometimes disagree on the count (Ao Ashi Season 2: MAL
            // has 12, AniList 24), so use MAL's, which the details panel and your list show, when it has one.
            // AniList's count is only a fallback while the tile is still AniList's show, not a later cour.
            var movedToSequel = sameDay[0].Mal is { } m && m.MalId != media.IdMal;
            var total = item?.NumEpisodes is > 0 ? item.NumEpisodes : movedToSequel ? null : media.Episodes;
            var final = total is > 0 && last == total;
            return new Entry
            {
                Item = item,
                AniList = media,
                Title = item?.Title ?? media.Title.Romaji ?? media.Title.English ?? "",
                EnglishTitle = item?.EnglishTitle ?? media.Title.English,
                ImageUri = item?.ImageUri ?? (media.CoverImage?.Large is { } url ? new Uri(url) : null),
                Airs = sameDay[0].AniList.AiringTime.ToLocalTime().DateTime,
                HasTime = true,
                Episode = (first == last ? $"Ep {last}" : $"Ep {first}–{last}") + (final ? "F" : ""),
                Popularity = media.Popularity ?? 0,
                TypeKey = (media.Format ?? "").ToLowerInvariant(),
                IsChinese = media.CountryOfOrigin == "CN",
                IsAdult = media.IsAdult || item?.IsAdult == true,
                Streams = media.StreamingSites.ToList(),
            };
        }

        /// <summary>From MAL alone: its weekly broadcast slot, with the episode number estimated.</summary>
        public static Entry FromMal(MediaItem item, DateTime date, TimeOnly? time)
        {
            var episode = EstimateEpisode(item, date, time);
            return new Entry
            {
                Item = item,
                Title = item.Title,
                EnglishTitle = item.EnglishTitle,
                ImageUri = item.ImageUri,
                Airs = date + (time?.ToTimeSpan() ?? TimeSpan.Zero),
                HasTime = time is not null,
                Episode = episode is { } ep ? $"Ep {ep.Number}{(ep.Final ? "F" : "")}" : null,
                EpisodeEstimated = true,
                Popularity = item.Members,
                // MAL has both "special" and "tv_special"; the panel has one Special chip for both.
                TypeKey = item.MediaType == "tv_special" ? "special" : item.MediaType ?? "",
                IsAdult = item.IsAdult,
            };
        }

        // MAL has no "TV short" type: it files those under TV.
        private static string? MalMediaType(string? format) => format switch
        {
            null => null,
            "TV_SHORT" => "tv",
            _ => format.ToLowerInvariant(),
        };
    }

    // ---- Drawing ----

    private static Brush Resource(string key) => (Brush)Application.Current.Resources[key];

    // animeschedule.net's blue, for today's header and the status pills. Not the Windows accent colour,
    // which can be grey and then today wouldn't stand out.
    private static readonly SolidColorBrush Highlight = new(Windows.UI.Color.FromArgb(0xFF, 0x2F, 0x6F, 0xC4));
    private static readonly SolidColorBrush OnHighlight = new(Microsoft.UI.Colors.White);
    private static readonly SolidColorBrush PillGrey = new(Windows.UI.Color.FromArgb(0xFF, 0x48, 0x48, 0x48));

    /// <summary>"18 DEC" over "Friday". Today's is blue and taller, so it sticks up above the others.</summary>
    private static FrameworkElement DayHeader(DateTime date, bool isToday)
    {
        var dateText = new TextBlock
        {
            Text = date.ToString("d MMM", CultureInfo.CurrentCulture).ToUpper(CultureInfo.CurrentCulture),
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        var dayText = new TextBlock
        {
            Text = CultureInfo.CurrentCulture.DateTimeFormat.GetDayName(date.DayOfWeek),
            FontSize = 20,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        // (Never set Foreground to null: that draws the text invisible rather than using the default colour.)
        if (isToday)
            dateText.Foreground = dayText.Foreground = OnHighlight;
        else
            dateText.Foreground = Resource("TextFillColorSecondaryBrush");

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(dateText);
        text.Children.Add(dayText);

        return new Border
        {
            Child = text,
            Height = isToday ? 72 : 60,
            VerticalAlignment = VerticalAlignment.Bottom,
            CornerRadius = isToday ? new CornerRadius(4, 4, 0, 0) : new CornerRadius(0),
            Background = isToday ? Highlight : Resource("CardTitleBrush"),
        };
    }

    /// <summary>
    /// One show: a bar with the episode number and air time, over the poster with the title along its
    /// bottom edge and your list status in the top-right corner.
    /// </summary>
    private UIElement Tile(Entry entry)
    {
        var bar = new Grid
        {
            Height = 28,
            Padding = new Thickness(4, 0, 4, 0),
            ColumnSpacing = 4,
            Background = Resource("CardTitleBrush"),
        };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        if (entry.Episode is { } episode)
            bar.Children.Add(Pill(episode, accent: false));

        var timeText = new TextBlock
        {
            Text = entry.HasTime ? FormatTime(TimeOnly.FromDateTime(entry.Airs)) : "Time ?",
            FontSize = 14,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(timeText, 1);
        bar.Children.Add(timeText);

        var poster = new AspectRatioPanel();
        var image = new Image
        {
            Stretch = Stretch.UniformToFill,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        PosterImage.SetDecodeWidth(image, 200);
        PosterImage.SetUri(image, entry.ImageUri);
        poster.Children.Add(image);
        // Title on a fade to black, so it stays readable on bright posters.
        var fade = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(0, 1) };
        fade.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0, 0, 0, 0), Offset = 0 });
        fade.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0xD8, 0, 0, 0), Offset = 0.55 });
        poster.Children.Add(new Border
        {
            VerticalAlignment = VerticalAlignment.Bottom,
            Padding = new Thickness(6, 26, 6, 6),
            Background = fade,
            Child = new TextBlock
            {
                Text = entry.Title,
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxLines = 4,
            },
        });

        // Top-right corner: your progress if you're watching it, otherwise the same status letter as the
        // list page's cards (P, C, H, D). Nothing for shows that aren't on your list.
        var item = entry.Item;
        var status = item is null ? "" : item.MyStatus == Statuses.Watching ? item.ProgressText : Statuses.Letter(item.MyStatus);
        if (status != "")
        {
            var badge = Pill(status, accent: true);
            badge.HorizontalAlignment = HorizontalAlignment.Right;
            badge.VerticalAlignment = VerticalAlignment.Top;
            badge.Margin = new Thickness(0, 4, 4, 0);
            poster.Children.Add(badge);
        }

        var tile = new StackPanel();
        tile.Children.Add(bar);
        tile.Children.Add(poster);

        var content = new Grid();
        content.Children.Add(tile);
        if (item is not null) content.Children.Add(new OpenBorder { Item = item });

        var button = new Button
        {
            Content = content,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
        };
        ToolTipService.SetToolTip(button, ToolTip(entry));
        button.Click += async (_, _) =>
        {
            if (entry.Item is { } malItem)
            {
                MainWindow.Instance.ShowDetails(malItem);
                UpdateLayout(); // the details panel may just have taken some of the calendar's room
                button.StartBringIntoView();
            }
            else if (entry.AniList is { } media)
                await Windows.System.Launcher.LaunchUriAsync(new Uri(media.Url));
        };
        return button;
    }

    private static Border Pill(string text, bool accent) => new()
    {
        Padding = new Thickness(5, 1, 5, 2),
        CornerRadius = new CornerRadius(3),
        VerticalAlignment = VerticalAlignment.Center,
        Background = accent ? Highlight : PillGrey,
        Child = new TextBlock
        {
            Text = text,
            FontSize = 11,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = OnHighlight,
        },
    };

    private static string ToolTip(Entry entry)
    {
        var lines = new List<string> { entry.Title };
        if (entry.EnglishTitle is { } english && english != entry.Title) lines.Add(english);
        if (entry.Item is { IsOnList: true } item) lines.Add($"On your list: {Caption(item)}");
        if (entry.Streams.Count > 0) lines.Add($"Streaming on {string.Join(", ", entry.Streams)}");
        if (entry.EpisodeEstimated && entry.Episode is not null)
            lines.Add("Episode number counted from the premiere date. A break or delay can throw this off.");
        if (entry.Item is null) lines.Add("AniList doesn't link this show to MyAnimeList. Click to open it on AniList.");
        return string.Join("\n", lines);
    }

    /// <summary>Your list status, or MAL's score for anything not on your list.</summary>
    private static string Caption(MediaItem item)
    {
        if (item.MyStatus == Statuses.Watching) return $"Watching · {item.ProgressText}";
        if (item.IsOnList) return Statuses.Display(item.MyStatus);
        return item.Mean > 0 ? $"★ {item.Mean:0.00}" : "";
    }

    /// <summary>
    /// Fallback only (AniList unreachable): which episode airs on this date, counting weeks since the premiere.
    /// Breaks and delays make that drift, so it's only shown while the count is still within the show's
    /// episode total, or for at most 26 weeks when the total isn't known (so not for long runners).
    /// </summary>
    private static (int Number, bool Final)? EstimateEpisode(MediaItem item, DateTime date, TimeOnly? time)
    {
        if (!DateOnly.TryParseExact(item.StartDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var premiere))
            return null;

        // MAL's dates are Japan dates, so compare in Japan time.
        var local = date + (time?.ToTimeSpan() ?? TimeSpan.FromHours(12));
        var japan = new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local)).ToOffset(TimeSpan.FromHours(9));
        var days = DateOnly.FromDateTime(japan.DateTime).DayNumber - premiere.DayNumber;

        // Rounded to the nearest week: a late-night premiere is sometimes dated the day before its broadcast slot.
        if (days < -3) return null;
        var number = (days + 3) / 7 + 1;
        if (item.NumEpisodes > 0 ? number > item.NumEpisodes : number > 26) return null;
        return (number, number == item.NumEpisodes);
    }

    // ---- Sorting and filtering (the Filters panel) ----

    /// <summary>Most popular first by default, like animeschedule.net.</summary>
    private static IEnumerable<Entry> Sort(IEnumerable<Entry> entries) =>
        AppSettings.Current.CalendarSort switch
        {
            "time" => entries.OrderBy(e => e.Airs).ThenByDescending(e => e.Popularity),
            "title" => entries.OrderBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase),
            _ => entries.OrderByDescending(e => e.Popularity).ThenBy(e => e.Airs),
        };

    /// <summary>18+ anime need both Settings > "Show adult (18+) content" and the calendar's "Show 18+" chip.</summary>
    private static bool AdultAllowed => AppSettings.Current.ShowAdultContent && AppSettings.Current.CalendarShowAdult;

    private static bool PassesFilters(Entry entry)
    {
        var s = AppSettings.Current;
        if (entry.IsAdult && !AdultAllowed) return false; // even for anime on your list
        if (s.CalendarAlwaysShowMyList && entry.Item is { IsOnList: true }) return true;
        if (s.CalendarHideChinese && entry.IsChinese) return false;

        var statusMatch = s.CalendarStatuses.Contains(entry.Item?.MyStatus ?? "none");
        var typeMatch = s.CalendarMediaTypes.Contains(entry.TypeKey);
        var streamMatch = entry.Streams.Any(s.CalendarStreams.Contains);

        // Exclude hides anything matching a selected chip. Include only shows anime that match a selected
        // chip in every group that has one (no chips selected in a group = that group doesn't filter).
        return s.CalendarExclude
            ? !statusMatch && !typeMatch && !streamMatch
            : (s.CalendarStatuses.Count == 0 || statusMatch)
              && (s.CalendarMediaTypes.Count == 0 || typeMatch)
              && (s.CalendarStreams.Count == 0 || streamMatch);
    }

    private static string FormatTime(TimeOnly time)
    {
        var use24 = AppSettings.Current.Calendar24Hour
                    ?? CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('H');
        return time.ToString(use24 ? "HH:mm" : "h:mm tt", CultureInfo.CurrentCulture);
    }

    /// <summary>
    /// One chip per streaming service in this week's schedule (most common first), plus any you'd
    /// selected before that aren't on this week. Laid out 4 to a row: WinUI has no wrapping panel.
    /// </summary>
    private void BuildStreamChips()
    {
        var sites = (_schedule ?? [])
            .Where(e => AdultAllowed || !e.Media.IsAdult)
            .SelectMany(e => e.Media.StreamingSites.Select(site => (e.Media.Id, site)))
            .Distinct()
            .GroupBy(x => x.site)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .ToList();
        if (_schedule is not null)
            sites.AddRange(AppSettings.Current.CalendarStreams.Where(s => !sites.Contains(s)));

        StreamChips.Children.Clear();
        StackPanel? row = null;
        foreach (var site in sites)
        {
            if (row is null || row.Children.Count == StreamChipsPerRow)
            {
                row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                StreamChips.Children.Add(row);
            }
            var chip = new ToggleButton { Content = site, Tag = site };
            chip.Checked += MultiChip_Toggled;
            chip.Unchecked += MultiChip_Toggled;
            row.Children.Add(chip);
        }

        // Without AniList there's no streaming data to filter on.
        StreamHeader.Visibility = StreamChips.Visibility = Ui.VisibleIf(sites.Count > 0);
        SyncFilterPanel();
    }

    /// <summary>Makes the chips match the saved settings.</summary>
    private void SyncFilterPanel()
    {
        _syncingChips = true; // so the chips' Checked/Unchecked handlers ignore these changes
        var s = AppSettings.Current;
        var use24 = s.Calendar24Hour ?? CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('H');
        Select(SortChips, s.CalendarSort);
        Select(WeekChips, s.CalendarWeekStart);
        Select(ClockChips, use24 ? "24" : "12");
        Select(ModeChips, s.CalendarExclude ? "exclude" : "include");
        foreach (var chip in Chips(StatusChips)) chip.IsChecked = s.CalendarStatuses.Contains((string)chip.Tag);
        foreach (var chip in Chips(TypeChips)) chip.IsChecked = s.CalendarMediaTypes.Contains((string)chip.Tag);
        foreach (var chip in Chips(StreamChips)) chip.IsChecked = s.CalendarStreams.Contains((string)chip.Tag);
        AlwaysShowListChip.IsChecked = s.CalendarAlwaysShowMyList;
        HideChineseChip.IsChecked = s.CalendarHideChinese;
        ShowAdultChip.IsChecked = s.CalendarShowAdult;
        ShowAdultChip.Visibility = Ui.VisibleIf(s.ShowAdultContent);
        _syncingChips = false;

        ModeHint.Text = s.CalendarExclude
            ? "Hide anime that match any selected chip."
            : "Only show anime that match the selected chips.";

        var count = s.CalendarStatuses.Count + s.CalendarMediaTypes.Count + s.CalendarStreams.Count
                    + (s.CalendarHideChinese ? 1 : 0) + (AdultAllowed ? 1 : 0);
        FiltersButtonText.Text = count > 0 ? $"Filters ({count})" : "Filters";
    }

    private static void Select(Panel group, string tag)
    {
        foreach (var chip in Chips(group)) chip.IsChecked = (string)chip.Tag == tag;
    }

    private static IEnumerable<ToggleButton> Chips(Panel panel) =>
        panel.Children.SelectMany(child => child switch
        {
            ToggleButton chip => new[] { chip },
            Panel inner => Chips(inner),
            _ => [],
        });

    // The chips react to Checked/Unchecked rather than Click: a screen reader (or other assistive tech)
    // switches a ToggleButton without raising Click.

    /// <summary>A chip in a pick-one group (like a radio button).</summary>
    private void SingleChip_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingChips) return;
        var chip = (ToggleButton)sender;
        // Clicking the selected chip again would switch it off; ApplyFilterChange switches it back on.
        if (chip.IsChecked != true)
        {
            ApplyFilterChange();
            return;
        }
        var tag = (string)chip.Tag;
        var s = AppSettings.Current;
        switch (((FrameworkElement)chip.Parent).Name)
        {
            case nameof(SortChips): s.CalendarSort = tag; break;
            case nameof(WeekChips): s.CalendarWeekStart = tag; break;
            case nameof(ClockChips): s.Calendar24Hour = tag == "24"; break;
            case nameof(ModeChips): s.CalendarExclude = tag == "exclude"; break;
        }
        ApplyFilterChange();
    }

    /// <summary>A chip that can be turned on and off by itself.</summary>
    private void MultiChip_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingChips) return;
        var s = AppSettings.Current;
        s.CalendarStatuses = Chips(StatusChips).Where(c => c.IsChecked == true).Select(c => (string)c.Tag).ToList();
        s.CalendarMediaTypes = Chips(TypeChips).Where(c => c.IsChecked == true).Select(c => (string)c.Tag).ToList();
        // No chips means no schedule was loaded: keep the saved choice rather than wiping it.
        if (StreamChips.Children.Count > 0)
            s.CalendarStreams = Chips(StreamChips).Where(c => c.IsChecked == true).Select(c => (string)c.Tag).ToList();
        s.CalendarAlwaysShowMyList = AlwaysShowListChip.IsChecked == true;
        s.CalendarHideChinese = HideChineseChip.IsChecked == true;
        s.CalendarShowAdult = ShowAdultChip.IsChecked == true;
        ApplyFilterChange();
    }

    private void ClearFilters_Click(object sender, RoutedEventArgs e)
    {
        var s = AppSettings.Current;
        s.CalendarExclude = false;
        s.CalendarStatuses = [];
        s.CalendarMediaTypes = [];
        s.CalendarStreams = [];
        s.CalendarHideChinese = false;
        s.CalendarShowAdult = false;
        s.CalendarAlwaysShowMyList = false;
        ApplyFilterChange();
    }

    private void ResetFilters_Click(object sender, RoutedEventArgs e)
    {
        var defaults = new AppSettings();
        var s = AppSettings.Current;
        s.CalendarSort = defaults.CalendarSort;
        s.CalendarWeekStart = defaults.CalendarWeekStart;
        s.Calendar24Hour = defaults.Calendar24Hour;
        s.CalendarExclude = defaults.CalendarExclude;
        s.CalendarStatuses = defaults.CalendarStatuses;
        s.CalendarMediaTypes = defaults.CalendarMediaTypes;
        s.CalendarStreams = defaults.CalendarStreams;
        s.CalendarHideChinese = defaults.CalendarHideChinese;
        s.CalendarShowAdult = defaults.CalendarShowAdult;
        s.CalendarAlwaysShowMyList = defaults.CalendarAlwaysShowMyList;
        ApplyFilterChange();
    }

    private void ApplyFilterChange()
    {
        AppSettings.Current.Save();
        SyncFilterPanel(); // also unchecks the other chips in a pick-one group
        if (!_loaded) return;
        // A different first day means a different 7 days, which needs that week's schedule.
        if (WeekStart() != _weekStart) _ = LoadAsync();
        else Build();
    }
}
