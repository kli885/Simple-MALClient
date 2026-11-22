using System.Diagnostics;
using MalClient.Core;
using MalClient.Core.Models;
using MalClient.ViewModels;

namespace MalClient.Services;

/// <summary>
/// A change to the user's list entry. Null fields are left as they are.
/// "Units" are episodes for anime and chapters for manga; volumes only apply to manga.
/// "Repeat" means rewatch (anime) or reread (manga).
/// </summary>
public sealed record ListChange(
    string? Status = null,
    int? Score = null,
    int? Units = null,
    int? Volumes = null,
    bool? IsRepeating = null,
    string? StartDate = null,
    string? FinishDate = null,
    int? Priority = null,
    int? TimesRepeated = null,
    int? RepeatValue = null,
    string? Tags = null,
    string? Comments = null);

/// <summary>The less common list fields (the website's "advanced" section), as last loaded or saved.</summary>
public sealed record ListEntryExtras(
    string? StartDate,
    string? FinishDate,
    int Priority,
    int TimesRepeated,
    int RepeatValue,
    IReadOnlyList<string> Tags,
    string Comments)
{
    public static readonly ListEntryExtras Empty = new(null, null, 0, 0, 0, [], "");

    public static ListEntryExtras From(AnimeListStatus? s) => s is null ? Empty : new(
        s.StartDate, s.FinishDate, s.Priority, s.NumTimesRewatched, s.RewatchValue, s.Tags ?? [], s.Comments ?? "");

    public static ListEntryExtras From(MangaListStatus? s) => s is null ? Empty : new(
        s.StartDate, s.FinishDate, s.Priority, s.NumTimesReread, s.RereadValue, s.Tags ?? [], s.Comments ?? "");
}

/// <summary>List edits shared by the card quick menu and the details panel.</summary>
public static class MediaActions
{
    /// <summary>Saves the change to MyAnimeList, updates the item, and returns the saved extra fields.
    /// Throws if MAL rejects it.</summary>
    public static async Task<ListEntryExtras> SaveAsync(MediaItem item, ListChange change)
    {
        var api = AppServices.RequireApi();
        bool statusChanged;
        ListEntryExtras extras;
        if (item.IsAnime)
        {
            var saved = await api.UpdateMyAnimeListStatusAsync(item.Id, new AnimeListUpdate
            {
                Status = change.Status,
                Score = change.Score,
                NumWatchedEpisodes = change.Units,
                IsRewatching = change.IsRepeating,
                StartDate = change.StartDate,
                FinishDate = change.FinishDate,
                Priority = change.Priority,
                NumTimesRewatched = change.TimesRepeated,
                RewatchValue = change.RepeatValue,
                Tags = change.Tags,
                Comments = change.Comments,
            }, CancellationToken.None);
            statusChanged = item.ApplyListStatus(saved);
            extras = ListEntryExtras.From(saved);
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
                StartDate = change.StartDate,
                FinishDate = change.FinishDate,
                Priority = change.Priority,
                NumTimesReread = change.TimesRepeated,
                RereadValue = change.RepeatValue,
                Tags = change.Tags,
                Comments = change.Comments,
            }, CancellationToken.None);
            statusChanged = item.ApplyListStatus(saved);
            extras = ListEntryExtras.From(saved);
        }
        if (statusChanged) AppServices.Store.NotifyListChanged();
        return extras;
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
