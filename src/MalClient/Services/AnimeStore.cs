using MalClient.Core.Models;
using MalClient.ViewModels;

namespace MalClient.Services;

/// <summary>Keeps one AnimeItem per anime id and the user's loaded list.</summary>
public sealed class AnimeStore
{
    private readonly Dictionary<int, AnimeItem> _items = new();
    private Task? _listLoad;

    /// <summary>Raised when an anime is added to, removed from, or moved between statuses on the user's list.</summary>
    public event EventHandler? ListChanged;

    public bool ListLoaded { get; private set; }
    public DateTime? ListLoadedAt { get; private set; }

    public IEnumerable<AnimeItem> ListItems => _items.Values.Where(i => i.IsOnList);

    public (AnimeItem Item, bool StatusChanged) Upsert(Anime anime, AnimeListStatus? listStatus)
    {
        if (!_items.TryGetValue(anime.Id, out var item))
            _items[anime.Id] = item = new AnimeItem(anime.Id);
        item.ApplyAnime(anime);
        var changed = item.ApplyListStatus(listStatus);
        return (item, changed);
    }

    /// <summary>For browse pages (search, seasonal, top). Their responses include my_list_status.</summary>
    public List<AnimeItem> UpsertAll(IEnumerable<AnimeEntry> entries)
    {
        var anyChanged = false;
        var result = new List<AnimeItem>();
        foreach (var entry in entries)
        {
            var (item, changed) = Upsert(entry.Node, entry.ListStatus ?? entry.Node.MyListStatus);
            anyChanged |= changed;
            result.Add(item);
        }
        if (anyChanged) NotifyListChanged();
        return result;
    }

    public AnimeItem GetOrCreate(Anime anime)
    {
        if (_items.TryGetValue(anime.Id, out var item))
            return item;
        _items[anime.Id] = item = new AnimeItem(anime.Id);
        item.ApplyAnime(anime);
        return item;
    }

    /// <summary>Loads the user's whole list once; pass force to re-download it.</summary>
    public Task LoadMyListAsync(bool force)
    {
        if (_listLoad is { IsCompleted: false }) return _listLoad;
        if (ListLoaded && !force) return Task.CompletedTask;
        return _listLoad = LoadCoreAsync();
    }

    private async Task LoadCoreAsync()
    {
        var entries = await AppServices.RequireApi().GetMyAnimeListAsync(CancellationToken.None);
        var onList = new HashSet<int>();
        foreach (var entry in entries)
        {
            Upsert(entry.Node, entry.ListStatus);
            onList.Add(entry.Node.Id);
        }
        // Anything removed from the list elsewhere (e.g. on the website) since we last looked.
        foreach (var item in _items.Values.Where(i => i.IsOnList && !onList.Contains(i.Id)).ToList())
            item.ApplyListStatus(null);

        ListLoaded = true;
        ListLoadedAt = DateTime.Now;
        NotifyListChanged();
    }

    public void NotifyListChanged() => ListChanged?.Invoke(this, EventArgs.Empty);

    public void Clear()
    {
        _items.Clear();
        ListLoaded = false;
        ListLoadedAt = null;
        NotifyListChanged();
    }
}
