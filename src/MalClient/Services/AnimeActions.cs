using System.Diagnostics;
using MalClient.Core;
using MalClient.Core.Models;
using MalClient.ViewModels;

namespace MalClient.Services;

/// <summary>Quick list edits used by the "…" menu on cards.</summary>
public static class AnimeActions
{
    public static Task IncrementEpisodeAsync(AnimeItem item)
    {
        var episodes = item.MyEpisodes + 1;
        if (item.NumEpisodes > 0 && episodes > item.NumEpisodes) return Task.CompletedTask;

        var update = new AnimeListUpdate { NumWatchedEpisodes = episodes };
        if (item.NumEpisodes > 0 && episodes == item.NumEpisodes)
            update.Status = Statuses.Completed;
        else if (item.MyStatus is null or Statuses.PlanToWatch)
            update.Status = Statuses.Watching;
        return ApplyAsync(item, update);
    }

    public static Task SetStatusAsync(AnimeItem item, string status)
    {
        var update = new AnimeListUpdate { Status = status };
        if (status == Statuses.Completed && item.NumEpisodes > 0)
            update.NumWatchedEpisodes = item.NumEpisodes;
        return ApplyAsync(item, update);
    }

    public static void OpenOnMal(AnimeItem item) =>
        Process.Start(new ProcessStartInfo($"https://myanimelist.net/anime/{item.Id}") { UseShellExecute = true });

    private static async Task ApplyAsync(AnimeItem item, AnimeListUpdate update)
    {
        try
        {
            var saved = await AppServices.RequireApi().UpdateMyListStatusAsync(item.Id, update, CancellationToken.None);
            if (item.ApplyListStatus(saved))
                AppServices.Store.NotifyListChanged();
        }
        catch (Exception e)
        {
            MainWindow.Instance.HandleError(e, $"Couldn't update {item.Title}");
        }
    }
}
