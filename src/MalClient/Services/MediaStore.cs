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

    public void NotifyListChanged() => ListChanged?.Invoke(this, EventArgs.Empty);

    public void Clear()
    {
        _items.Clear();
        _loads.Clear();
        _loadedAt.Clear();
        NotifyListChanged();
    }
}
