using System.Diagnostics;
using MalClient.Core;
using MalClient.Core.Models;
using MalClient.ViewModels;

namespace MalClient.Services;

/// <summary>
/// A change to the user's list entry. Null fields are left as they are.
/// "Units" are episodes for anime and chapters for manga; volumes only apply to manga.
/// </summary>
public sealed record ListChange(
    string? Status = null,
    int? Score = null,
    int? Units = null,
    int? Volumes = null,
    bool? IsRepeating = null);

/// <summary>List edits shared by the card quick menu and the details panel.</summary>
public static class MediaActions
{
    /// <summary>Saves the change to MyAnimeList and updates the item. Throws if MAL rejects it.</summary>
    public static async Task SaveAsync(MediaItem item, ListChange change)
    {
        var api = AppServices.RequireApi();
        bool statusChanged;
        if (item.IsAnime)
        {
            var saved = await api.UpdateMyAnimeListStatusAsync(item.Id, new AnimeListUpdate
            {
                Status = change.Status,
                Score = change.Score,
                NumWatchedEpisodes = change.Units,
                IsRewatching = change.IsRepeating,
            }, CancellationToken.None);
            statusChanged = item.ApplyListStatus(saved);
        }
        else
        {
            var saved = await api.UpdateMyMangaListStatusAsync(item.Id, new MangaListUpdate
            {
                Status = change.Status,
                Score = change.Score,
                NumChaptersRead = change.Units,
                NumVolumesRead = change.Volumes,
                IsRereading = change.IsRepeating,
            }, CancellationToken.None);
            statusChanged = item.ApplyListStatus(saved);
        }
        if (statusChanged) AppServices.Store.NotifyListChanged();
    }

    /// <summary>Removes the title from the user's list. Throws if MAL rejects it.</summary>
    public static async Task RemoveAsync(MediaItem item)
    {
        var api = AppServices.RequireApi();
        bool statusChanged;
        if (item.IsAnime)
        {
            await api.RemoveAnimeFromMyListAsync(item.Id, CancellationToken.None);
            statusChanged = item.ApplyListStatus((AnimeListStatus?)null);
        }
        else
        {
            await api.RemoveMangaFromMyListAsync(item.Id, CancellationToken.None);
            statusChanged = item.ApplyListStatus((MangaListStatus?)null);
        }
        if (statusChanged) AppServices.Store.NotifyListChanged();
    }

    /// <summary>+1 episode / chapter, marking it completed when the last one is reached.</summary>
    public static Task IncrementAsync(MediaItem item)
    {
        var units = item.MyUnits + 1;
        if (item.TotalUnits > 0 && units > item.TotalUnits) return Task.CompletedTask;

        string? status = null;
        if (item.TotalUnits > 0 && units == item.TotalUnits)
            status = Statuses.Completed;
        else if (item.MyStatus is null || item.MyStatus == Statuses.Planned(item.Kind))
            status = Statuses.InProgress(item.Kind);

        return QuickSaveAsync(item, new ListChange(Status: status, Units: units));
    }

    public static Task SetStatusAsync(MediaItem item, string status)
    {
        var change = new ListChange(Status: status);
        if (status == Statuses.Completed)
        {
            change = change with
            {
                Units = item.TotalUnits > 0 ? item.TotalUnits : null,
                Volumes = !item.IsAnime && item.NumVolumes > 0 ? item.NumVolumes : null,
            };
        }
        return QuickSaveAsync(item, change);
    }

    public static void OpenOnMal(MediaItem item) =>
        Process.Start(new ProcessStartInfo(item.MalUrl) { UseShellExecute = true });

    private static async Task QuickSaveAsync(MediaItem item, ListChange change)
    {
        try
        {
            await SaveAsync(item, change);
        }
        catch (Exception e)
        {
            MainWindow.Instance.HandleError(e, $"Couldn't update {item.Title}");
        }
    }
}
