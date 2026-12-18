using MalClient.Core.Api;
using MalClient.Core;
using MalClient.Core.Models;
using MalClient.ViewModels;

namespace MalClient.Services;

/// <summary>Keeps one MediaItem per anime/manga and the user's loaded lists.</summary>
public sealed class MediaStore
{
    private readonly Dictionary<(MediaKind, int), MediaItem> _items = new();
    private readonly Dictionary<MediaKind, Task> _loads = new();
    private readonly Dictionary<MediaKind, DateTime> _loadedAt = new();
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

    public (MediaItem Item, bool StatusChanged) Upsert(Anime anime, AnimeListStatus? listStatus)
    {
        var item = GetOrAdd(MediaKind.Anime, anime.Id);
        item.ApplyAnime(anime);
        _animeFromMal.Add(anime.Id);
        return (item, item.ApplyListStatus(listStatus));
    }

    public (MediaItem Item, bool StatusChanged) Upsert(Manga manga, MangaListStatus? listStatus)
    {
        var item = GetOrAdd(MediaKind.Manga, manga.Id);
        item.ApplyManga(manga);
        return (item, item.ApplyListStatus(listStatus));
    }

    /// <summary>For browse pages (search, seasonal, top). Their responses include my_list_status.</summary>
    public List<MediaItem> UpsertAll(IEnumerable<AnimeEntry> entries)
    {
        var anyChanged = false;
        var result = new List<MediaItem>();
        foreach (var entry in entries)
        {
            var (item, changed) = Upsert(entry.Node, entry.ListStatus ?? entry.Node.MyListStatus);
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

    /// <summary>Loads the user's whole anime or manga list once; pass force to re-download it.</summary>
    public Task LoadMyListAsync(MediaKind kind, bool force)
    {
        if (_loads.TryGetValue(kind, out var running) && !running.IsCompleted) return running;
        if (IsListLoaded(kind) && !force) return Task.CompletedTask;
        return _loads[kind] = LoadCoreAsync(kind);
    }

    private async Task LoadCoreAsync(MediaKind kind)
    {
        var api = AppServices.RequireApi();
        var onList = new HashSet<int>();
        if (kind == MediaKind.Anime)
        {
            foreach (var entry in await api.GetMyAnimeListAsync(CancellationToken.None))
            {
                Upsert(entry.Node, entry.ListStatus);
                onList.Add(entry.Node.Id);
            }
        }
        else
        {
            foreach (var entry in await api.GetMyMangaListAsync(CancellationToken.None))
            {
                Upsert(entry.Node, entry.ListStatus);
                onList.Add(entry.Node.Id);
            }
        }

        // Anything removed from the list elsewhere (e.g. on the website) since we last looked.
        foreach (var item in ListItems(kind).Where(i => !onList.Contains(i.Id)).ToList())
        {
            if (item.IsAnime) item.ApplyListStatus((AnimeListStatus?)null);
            else item.ApplyListStatus((MangaListStatus?)null);
        }

        _loadedAt[kind] = DateTime.Now;
        NotifyListChanged();
    }

    /// <summary>
    /// Every anime currently airing (not just ones on the user's list), most popular first.
    /// Downloaded again only when the last copy is over an hour old.
    /// </summary>
    public Task<List<MediaItem>> LoadAllAiringAsync()
    {
        if (_airingLoad is { IsCompleted: false }) return _airingLoad;
        if (_airingLoad is { IsCompletedSuccessfully: true } && DateTime.Now - _airingLoadedAt < TimeSpan.FromHours(1))
            return _airingLoad;
        return _airingLoad = LoadAllAiringCoreAsync();
    }

    private async Task<List<MediaItem>> LoadAllAiringCoreAsync()
    {
        var entries = await AppServices.RequireApi().GetAiringAnimeAsync(CancellationToken.None);
        _airingLoadedAt = DateTime.Now;
        return UpsertAll(entries.OrderByDescending(e => e.Node.NumListUsers ?? 0));
    }

    /// <summary>
    /// AniList's schedule for the 7 days starting at local midnight on <paramref name="firstDay"/>.
    /// Downloaded again only when the last copy is over an hour old (or the last try failed).
    /// </summary>
    public Task<List<AiringEpisode>> LoadAiringScheduleAsync(DateTime firstDay)
    {
        firstDay = firstDay.Date;
        if (_schedules.TryGetValue(firstDay, out var cached) &&
            (!cached.Load.IsCompleted || (cached.Load.IsCompletedSuccessfully && DateTime.Now - cached.At < TimeSpan.FromHours(1))))
            return cached.Load;

        var from = new DateTimeOffset(firstDay, TimeZoneInfo.Local.GetUtcOffset(firstDay));
        var end = firstDay.AddDays(7);
        var to = new DateTimeOffset(end, TimeZoneInfo.Local.GetUtcOffset(end));
        var load = AppServices.AniList.GetAiringScheduleAsync(from, to, CancellationToken.None);
        _schedules[firstDay] = (load, DateTime.Now);
        return load;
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
            if (anime is not null) anyChanged |= Upsert(anime, anime.MyListStatus).StatusChanged;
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
    public void ForgetAllAiring() => _airingLoad = null;

    public void NotifyListChanged() => ListChanged?.Invoke(this, EventArgs.Empty);

    public void Clear()
    {
        _items.Clear();
        _loads.Clear();
        _loadedAt.Clear();
        _animeFromMal.Clear();
        _sequelOf.Clear();
        _airingLoad = null;
        NotifyListChanged();
    }
}
