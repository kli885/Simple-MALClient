using SimpleMALClient.Core.Api;
using SimpleMALClient.Core;
using SimpleMALClient.Core.Models;
using SimpleMALClient.ViewModels;

namespace SimpleMALClient.Services;

/// <summary>Keeps one MediaItem per anime/manga and the user's loaded lists.</summary>
public sealed partial class MediaStore
{
    private readonly Dictionary<(MediaKind, int), MediaItem> _items = new();
    private readonly Dictionary<MediaKind, Task> _loads = new();
    private readonly Dictionary<MediaKind, DateTime> _loadedAt = new();
    private readonly HashSet<MediaKind> _current = new();
    /// <summary>Goes up on sign-out, so downloads still running for the old account are dropped.</summary>
    private int _session;
    /// <summary>MAL's sequel for anime looked up by ResolveSplitCour (null = it has none).</summary>
    private readonly Dictionary<int, int?> _sequelOf = new();
    /// <summary>Anime whose card data came from MAL (not just from a link or from AniList).</summary>
    private readonly HashSet<int> _animeFromMal = new();
    private Task<List<MediaItem>>? _airingLoad;
    private DateTime _airingLoadedAt;
    private readonly Dictionary<DateTime, (Task<List<AiringEpisode>> Load, DateTime At)> _schedules = new();

    /// <summary>Raised when a title is added to, removed from, or moved between statuses on a list.</summary>
    public event EventHandler? ListChanged;

    public bool IsListLoaded(MediaKind kind) => _loadedAt.ContainsKey(kind);

    public DateTime? ListLoadedAt(MediaKind kind) => _loadedAt.TryGetValue(kind, out var at) ? at : null;

    public IEnumerable<MediaItem> ListItems(MediaKind kind) =>
        _items.Values.Where(i => i.Kind == kind && i.IsOnList);

    // ---- Edits vs downloads ----
    // Saved copies let you edit a card while its page is still refreshing. That download may have left MAL
    // before your edit arrived, so its list entry for that title is out of date and must not undo the edit.

    private long _editCount;
    private readonly Dictionary<(MediaKind, int), long> _lastEdit = new();

    /// <summary>Note this before starting a download, and pass it to Upsert with the results.</summary>
    public long EditStamp => _editCount;

    private bool EditedSince(MediaKind kind, int id, long stamp) =>
        _lastEdit.TryGetValue((kind, id), out var edit) && edit > stamp;

    /// <summary>Call after MAL has accepted a change to the user's list entry.</summary>
    public void RecordEdit(MediaItem item)
    {
        _lastEdit[(item.Kind, item.Id)] = ++_editCount;
        SaveMyList(item.Kind);
    }

    /// <param name="stamp">EditStamp from before the download started.</param>
    public (MediaItem Item, bool StatusChanged) Upsert(Anime anime, AnimeListStatus? listStatus, long stamp)
    {
        var item = GetOrAdd(MediaKind.Anime, anime.Id);
        item.ApplyAnime(anime);
        _animeFromMal.Add(anime.Id);
        return (item, !EditedSince(MediaKind.Anime, anime.Id, stamp) && item.ApplyListStatus(listStatus));
    }

    /// <inheritdoc cref="Upsert(Anime, AnimeListStatus?, long)"/>
    public (MediaItem Item, bool StatusChanged) Upsert(Manga manga, MangaListStatus? listStatus, long stamp)
    {
        var item = GetOrAdd(MediaKind.Manga, manga.Id);
        item.ApplyManga(manga);
        return (item, !EditedSince(MediaKind.Manga, manga.Id, stamp) && item.ApplyListStatus(listStatus));
    }

    /// <summary>
    /// For a saved copy of a browse page. Leaves list entries alone (the user's list is a better source than
    /// an old page), and card data too where MAL has already sent something newer.
    /// </summary>
    public List<MediaItem> FromSavedPage(IEnumerable<AnimeEntry> entries) => entries.Select(entry =>
    {
        var item = GetOrAdd(MediaKind.Anime, entry.Node.Id);
        if (!_animeFromMal.Contains(item.Id)) item.ApplyAnime(entry.Node);
        return item;
    }).ToList();

    /// <summary>For browse pages (search, seasonal, top). Their responses include my_list_status.</summary>
    public List<MediaItem> UpsertAll(IEnumerable<AnimeEntry> entries, long stamp)
    {
        var anyChanged = false;
        var result = new List<MediaItem>();
        foreach (var entry in entries)
        {
            var (item, changed) = Upsert(entry.Node, entry.ListStatus ?? entry.Node.MyListStatus, stamp);
            anyChanged |= changed;
            result.Add(item);
        }
        if (anyChanged) NotifyListChanged();
        return result;
    }

    /// <summary>For links (related titles, recommendations) where the list status isn't known yet.</summary>
    public MediaItem GetOrCreate(Anime anime) => GetOrCreate(MediaKind.Anime, anime.Id, i => i.ApplyAnime(anime));

    public MediaItem GetOrCreate(Manga manga) => GetOrCreate(MediaKind.Manga, manga.Id, i => i.ApplyManga(manga));

    private MediaItem GetOrCreate(MediaKind kind, int id, Action<MediaItem> fill)
    {
        if (_items.TryGetValue((kind, id), out var existing)) return existing;
        var item = GetOrAdd(kind, id);
        fill(item);
        return item;
    }

    private MediaItem GetOrAdd(MediaKind kind, int id)
    {
        if (!_items.TryGetValue((kind, id), out var item))
            _items[(kind, id)] = item = new MediaItem(kind, id);
        return item;
    }

    // ---- The user's lists ----

    private static string ListKey(MediaKind kind) => kind == MediaKind.Anime ? "list-anime" : "list-manga";

    /// <summary>True if the list was downloaded since the app started (not just read from disk), under an hour ago.</summary>
    public bool IsListCurrent(MediaKind kind) =>
        _current.Contains(kind) && DateTime.Now - ListLoadedAt(kind) < MaxListAge;

    private static readonly TimeSpan MaxListAge = TimeSpan.FromHours(1);

    /// <summary>Fills the list from the copy saved on disk, if there is one and nothing is loaded yet.</summary>
    public async Task RestoreMyListAsync(MediaKind kind)
    {
        if (IsListLoaded(kind)) return;
        var session = _session;
        if (kind == MediaKind.Anime)
        {
            var saved = await AppServices.Cache.ReadAsync<List<AnimeEntry>>(ListKey(kind));
            if (saved is null || IsListLoaded(kind) || session != _session) return;
            // Stamp 0: anything edited since the app started is newer than the saved copy.
            foreach (var entry in saved.Data) Upsert(entry.Node, entry.ListStatus, stamp: 0);
            _loadedAt[kind] = saved.SavedAt.ToLocalTime();
        }
        else
        {
            var saved = await AppServices.Cache.ReadAsync<List<MangaEntry>>(ListKey(kind));
            if (saved is null || IsListLoaded(kind) || session != _session) return;
            foreach (var entry in saved.Data) Upsert(entry.Node, entry.ListStatus, stamp: 0);
            _loadedAt[kind] = saved.SavedAt.ToLocalTime();
        }
        NotifyListChanged();
    }

    /// <summary>Saves the list as it is now, so it can be shown straight away next time.</summary>
    private void SaveMyList(MediaKind kind)
    {
        if (ListLoadedAt(kind) is not { } loadedAt) return; // only part of the list is known
        var cache = AppServices.Cache;
        var savedAt = loadedAt.ToUniversalTime();
        if (kind == MediaKind.Anime)
            cache.Write(ListKey(kind), ListItems(kind).Select(i => i.ToAnimeEntry()).ToList(), cache.Generation, savedAt);
        else
            cache.Write(ListKey(kind), ListItems(kind).Select(i => i.ToMangaEntry()).ToList(), cache.Generation, savedAt);
    }

    /// <summary>
    /// Makes sure an item's progress is what MAL has now, not from a saved copy, before changing it relative
    /// to that (+1). Otherwise it could undo progress made on the website.
    /// </summary>
    public async Task EnsureEntryCurrentAsync(MediaItem item)
    {
        if (_loads.TryGetValue(item.Kind, out var running) && !running.IsCompleted)
        {
            try
            {
                await running;
            }
            catch (Exception)
            {
                // Reported by the page that started it. Ask about just this title instead.
            }
        }
        if (IsListCurrent(item.Kind)) return;

        var api = AppServices.RequireApi();
        var stamp = EditStamp;
        bool statusChanged;
        if (item.IsAnime)
        {
            var anime = await api.GetAnimeAsync(item.Id, CancellationToken.None);
            statusChanged = Upsert(anime, anime.MyListStatus, stamp).StatusChanged;
        }
        else
        {
            var manga = await api.GetMangaDetailsAsync(item.Id, CancellationToken.None);
            statusChanged = Upsert(manga, manga.MyListStatus, stamp).StatusChanged;
        }
        if (statusChanged) NotifyListChanged();
    }

    /// <summary>
    /// Downloads the user's whole anime or manga list, unless that was already done in this run less than
    /// an hour ago. Pass force to download it anyway.
    /// </summary>
    public Task LoadMyListAsync(MediaKind kind, bool force)
    {
        if (_loads.TryGetValue(kind, out var running) && !running.IsCompleted) return running;
        if (IsListCurrent(kind) && !force) return Task.CompletedTask;
        return _loads[kind] = LoadCoreAsync(kind);
    }

    private async Task LoadCoreAsync(MediaKind kind)
    {
        var api = AppServices.RequireApi();
        var stamp = EditStamp;
        var session = _session;
        var onList = new HashSet<int>();
        if (kind == MediaKind.Anime)
        {
            var entries = await api.GetMyAnimeListAsync(CancellationToken.None);
            if (session != _session) return; // signed out meanwhile
            foreach (var entry in entries)
            {
                Upsert(entry.Node, entry.ListStatus, stamp);
                onList.Add(entry.Node.Id);
            }
        }
        else
        {
            var entries = await api.GetMyMangaListAsync(CancellationToken.None);
            if (session != _session) return;
            foreach (var entry in entries)
            {
                Upsert(entry.Node, entry.ListStatus, stamp);
                onList.Add(entry.Node.Id);
            }
        }

        // Anything removed from the list elsewhere (e.g. on the website) since we last looked.
        foreach (var item in ListItems(kind).Where(i => !onList.Contains(i.Id) && !EditedSince(kind, i.Id, stamp)).ToList())
        {
            if (item.IsAnime) item.ApplyListStatus((AnimeListStatus?)null);
            else item.ApplyListStatus((MangaListStatus?)null);
        }

        _loadedAt[kind] = DateTime.Now;
        _current.Add(kind);
        SaveMyList(kind);
        NotifyListChanged();
    }

    /// <summary>
    /// Every anime currently airing (not just ones on the user's list), most popular first.
    /// Downloaded again only when the last copy is over an hour old.
    /// </summary>
    /// <param name="force">Download it again however recent the last copy is.</param>
    public Task<List<MediaItem>> LoadAllAiringAsync(bool force = false)
    {
        if (_airingLoad is { IsCompleted: false }) return _airingLoad;
        if (!force && _airingLoad is { IsCompletedSuccessfully: true } && DateTime.Now - _airingLoadedAt < TimeSpan.FromHours(1))
            return _airingLoad;
        var lastGood = _airingLoad is { IsCompletedSuccessfully: true } ? _airingLoad : null;
        return _airingLoad = LoadAllAiringCoreAsync(lastGood);
    }

    private async Task<List<MediaItem>> LoadAllAiringCoreAsync(Task<List<MediaItem>>? lastGood)
    {
        var stamp = EditStamp;
        var session = _session;
        List<AnimeEntry> entries;
        try
        {
            entries = await AppServices.RequireApi().GetAiringAnimeAsync(CancellationToken.None);
        }
        catch (Exception) when (lastGood is not null && session == _session)
        {
            _airingLoad = lastGood; // still there for the next visit
            throw;
        }
        _airingLoadedAt = DateTime.Now;
        return UpsertAll(entries.OrderByDescending(e => e.Node.NumListUsers ?? 0), stamp);
    }

    /// <summary>
    /// AniList's schedule for the 7 days starting at local midnight on <paramref name="firstDay"/>.
    /// Downloaded again only when the last copy is over an hour old (or the last try failed).
    /// </summary>
    /// <param name="force">Download it again however recent the last copy is.</param>
    public Task<List<AiringEpisode>> LoadAiringScheduleAsync(DateTime firstDay, bool force = false)
    {
        firstDay = firstDay.Date;
        if (_schedules.TryGetValue(firstDay, out var cached) &&
            (!cached.Load.IsCompleted || (!force && cached.Load.IsCompletedSuccessfully && DateTime.Now - cached.At < TimeSpan.FromHours(1))))
            return cached.Load;

        var from = new DateTimeOffset(firstDay, TimeZoneInfo.Local.GetUtcOffset(firstDay));
        var end = firstDay.AddDays(7);
        var to = new DateTimeOffset(end, TimeZoneInfo.Local.GetUtcOffset(end));
        var load = LoadAsync();
        _schedules[firstDay] = (load, DateTime.Now);
        return load;

        async Task<List<AiringEpisode>> LoadAsync()
        {
            try
            {
                return await AppServices.AniList.GetAiringScheduleAsync(from, to, CancellationToken.None);
            }
            catch (Exception) when (cached.Load is { IsCompletedSuccessfully: true })
            {
                _schedules[firstDay] = cached; // still there for the next visit
                throw;
            }
        }
    }

    /// <summary>
    /// Loads MAL's card data (poster, title, rating, your list entry) for any of these anime the app has
    /// only seen elsewhere, e.g. on AniList's schedule. Ones that fail keep what they had.
    /// </summary>
    public async Task FillAnimeFromMalAsync(IEnumerable<int> animeIds)
    {
        var missing = animeIds.Where(id => !_animeFromMal.Contains(id)).Distinct().ToList();
        if (missing.Count == 0) return;

        var api = AppServices.RequireApi();
        var stamp = EditStamp;
        using var gate = new SemaphoreSlim(4); // a few at a time, to go easy on MAL
        var results = await Task.WhenAll(missing.Select(async id =>
        {
            await gate.WaitAsync();
            try
            {
                return await api.GetAnimeAsync(id, CancellationToken.None);
            }
            catch (Exception e) when (e is HttpRequestException or MalApiException or TaskCanceledException)
            {
                return null;
            }
            finally
            {
                gate.Release();
            }
        }));

        var anyChanged = false;
        foreach (var anime in results)
            if (anime is not null) anyChanged |= Upsert(anime, anime.MyListStatus, stamp).StatusChanged;
        if (anyChanged) NotifyListChanged();
    }

    /// <summary>
    /// For split-cour shows: AniList often lists both cours as one show (Ao Ashi Season 2: 24 episodes) where
    /// MAL has an entry per cour (Season 2 with 12, then Season 2 Part 2). For any episode numbered past its
    /// MAL entry's count, loads that entry's sequel so ResolveSplitCour can move the episode onto it.
    /// </summary>
    public async Task LoadSplitCoursAsync(IReadOnlyList<(int MalId, int Episode)> episodes)
    {
        var api = AppServices.RequireApi();
        for (var round = 0; round < MaxCourHops; round++)
        {
            // Episodes still past their entry's count, whose entry hasn't been asked about its sequel yet.
            var ask = episodes
                .Select(e => ResolveSplitCour(e.MalId, e.Episode))
                .Where(e => _items.TryGetValue((MediaKind.Anime, e.MalId), out var item)
                            && item.NumEpisodes > 0 && e.Episode > item.NumEpisodes
                            && !_sequelOf.ContainsKey(e.MalId))
                .Select(e => e.MalId)
                .Distinct()
                .ToList();
            if (ask.Count == 0) return;

            foreach (var id in ask)
            {
                try
                {
                    _sequelOf[id] = await api.GetSequelIdAsync(id, CancellationToken.None);
                }
                catch (Exception e) when (e is HttpRequestException or MalApiException or TaskCanceledException)
                {
                    _sequelOf[id] = null; // keep AniList's numbering for this one
                }
            }
            await FillAnimeFromMalAsync(ask.Select(id => _sequelOf[id]).OfType<int>());
        }
    }

    private const int MaxCourHops = 3;

    /// <summary>
    /// Maps an AniList episode onto the MAL entry it belongs to, e.g. Ao Ashi Season 2 episode 13 becomes
    /// Season 2 Part 2 episode 1. Only follows sequels that LoadSplitCoursAsync found and that are TV/ONA
    /// series like the original (not a movie). Anything else comes back unchanged.
    /// </summary>
    public (int MalId, int Episode) ResolveSplitCour(int malId, int episode)
    {
        for (var hop = 0; hop < MaxCourHops; hop++)
        {
            if (!_items.TryGetValue((MediaKind.Anime, malId), out var item)
                || item.NumEpisodes <= 0 || episode <= item.NumEpisodes
                || _sequelOf.GetValueOrDefault(malId) is not int sequelId
                || !_items.TryGetValue((MediaKind.Anime, sequelId), out var sequel)
                || sequel.MediaType != item.MediaType)
                break;
            episode -= item.NumEpisodes;
            malId = sequelId;
        }
        return (malId, episode);
    }

    /// <summary>Drops the cached list of airing anime, e.g. after the adult-content setting changes.</summary>
    public void ForgetAllAiring()
    {
        _airingLoad = null;
        _calendarWeeks.Clear();
        _ = AppServices.Cache.ClearAsync(CalendarFolder);
    }

    public void NotifyListChanged() => ListChanged?.Invoke(this, EventArgs.Empty);

    public void Clear()
    {
        _items.Clear();
        _loads.Clear();
        _loadedAt.Clear();
        _current.Clear();
        _lastEdit.Clear();
        _session++;
        _calendarWeeks.Clear();
        _animeFromMal.Clear();
        _sequelOf.Clear();
        _airingLoad = null;
        NotifyListChanged();
    }
}
