using System.Net;
using SimpleMALClient.Core;

namespace SimpleMALClient.Services;

/// <summary>
/// Saves the poster of everything on the user's lists, slowly and in the background, so the list pages look
/// complete offline. Also deletes other posters that haven't been seen for two weeks. Use on the UI thread.
/// </summary>
public sealed class ListPosterSaver
{
    private static readonly TimeSpan KeepUnseen = TimeSpan.FromDays(14);
    /// <summary>Pause between downloads, to go easy on MAL.</summary>
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(100);
    private const int MaxProblems = 3;

    private readonly HashSet<Uri> _missingOnMal = new();
    private DateTime _tidiedAt;
    private bool _on, _running, _again;
    /// <summary>Goes up when stopped, so a run that was still going notices.</summary>
    private int _stops;

    public ListPosterSaver(MediaStore store) => store.ListChanged += (_, _) => Update();

    /// <summary>Call once the user is signed in.</summary>
    public void Start()
    {
        _on = true;
        Update();
    }

    /// <summary>Until the next Start: after signing out, or clearing the cache (or it would fill up again right away).</summary>
    public void Stop()
    {
        _on = false;
        _stops++;
    }

    /// <summary>Saves whatever isn't saved yet, e.g. because a title was added or MAL couldn't be reached before.</summary>
    public async void Update()
    {
        _again = true;
        if (_running) return;
        _running = true;
        try
        {
            while (_on && _again)
            {
                _again = false;
                await RunAsync();
            }
        }
        finally
        {
            _running = false;
        }
    }

    private async Task RunAsync()
    {
        var stops = _stops;
        var animeKnown = await LoadListAsync(MediaKind.Anime);
        if (stops != _stops) return;
        var mangaKnown = await LoadListAsync(MediaKind.Manga);
        if (stops != _stops) return;

        var posters = AppServices.Posters;
        var store = AppServices.Store;
        var onLists = store.ListItems(MediaKind.Anime).Concat(store.ListItems(MediaKind.Manga))
            .Select(i => i.ImageUri).OfType<Uri>().ToList();

        // Only with both lists known: otherwise it could delete posters that are on the missing one.
        if (animeKnown && mangaKnown && DateTime.Now - _tidiedAt > TimeSpan.FromDays(1))
        {
            _tidiedAt = DateTime.Now;
            await posters.DeleteUnseenAsync(KeepUnseen, onLists);
        }

        var toSave = await Task.Run(() => onLists.Where(p => posters.Find(p) is null).ToList());
        var problems = 0;
        foreach (var poster in toSave)
        {
            if (stops != _stops) return;
            if (_missingOnMal.Contains(poster)) continue;
            try
            {
                await posters.DownloadAsync(poster);
            }
            catch (Exception e) when (e is InvalidDataException or HttpRequestException { StatusCode: HttpStatusCode.NotFound or HttpStatusCode.Gone })
            {
                _missingOnMal.Add(poster); // no point asking again
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
            {
                // Offline, MAL is having trouble, or the disk is full. The next Update tries again.
                if (++problems == MaxProblems) return;
            }
            await Task.Delay(Pause);
        }
    }

    /// <summary>The saved copy of a list will do. Without one (its page was never opened) it's downloaded.</summary>
    private static async Task<bool> LoadListAsync(MediaKind kind)
    {
        var store = AppServices.Store;
        try
        {
            await store.RestoreMyListAsync(kind);
            if (!store.IsListLoaded(kind)) await store.LoadMyListAsync(kind, force: false);
        }
        catch (Exception)
        {
            // The list's own page reports problems; here it only means trying again later.
        }
        return store.IsListLoaded(kind);
    }
}
