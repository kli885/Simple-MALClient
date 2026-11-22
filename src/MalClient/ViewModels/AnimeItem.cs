using MalClient.Core;
using MalClient.Core.Models;

namespace MalClient.ViewModels;

/// <summary>
/// One anime as shown in the UI. There is a single instance per anime id (see AnimeStore), shared by
/// every page, so an edit in the details panel updates every card showing that anime.
/// </summary>
public sealed class AnimeItem(int id) : Bindable
{
    public int Id { get; } = id;

    public string Title { get; private set; } = "";
    public string? EnglishTitle { get; private set; }
    public Uri? ImageUri { get; private set; }
    public string? MediaType { get; private set; }
    public int NumEpisodes { get; private set; }
    public double Mean { get; private set; }
    public string? AiringStatus { get; private set; }
    public Broadcast? Broadcast { get; private set; }
    public AnimeSeason? StartSeason { get; private set; }

    public string? MyStatus { get; private set; }
    public int MyEpisodes { get; private set; }
    public int MyScore { get; private set; }
    public bool IsRewatching { get; private set; }
    public DateTimeOffset? UpdatedAt { get; private set; }

    public bool IsOnList => MyStatus is not null;
    public string MediaTypeText => Formatting.MediaType(MediaType);
    public string EpisodesTotalText => NumEpisodes > 0 ? NumEpisodes.ToString() : "?";
    public string ProgressText => $"{MyEpisodes}/{EpisodesTotalText}";

    // The little box in the top-right corner of each card, like Drutol's: status letter, progress, your score.
    // For anime not on your list it shows the MAL average score instead.
    public string BadgeLine1 => IsOnList ? Statuses.Letter(MyStatus) : "";
    public string BadgeLine2 => IsOnList ? ProgressText : Mean > 0 ? $"★ {Mean:0.00}" : "";
    public string BadgeLine3 => IsOnList ? (MyScore > 0 ? MyScore.ToString() : "N/A") : "";
    public bool HasBadge => IsOnList || Mean > 0;

    /// <summary>Copies whatever fields this response included; absent fields keep their old values.</summary>
    public void ApplyAnime(Anime anime)
    {
        if (!string.IsNullOrEmpty(anime.Title)) Title = anime.Title;
        if (anime.AlternativeTitles is { } alt) EnglishTitle = string.IsNullOrWhiteSpace(alt.En) ? null : alt.En;
        var picture = anime.MainPicture?.Large ?? anime.MainPicture?.Medium;
        if (picture is not null) ImageUri = new Uri(picture);
        if (anime.MediaType is not null) MediaType = anime.MediaType;
        if (anime.NumEpisodes is not null) NumEpisodes = anime.NumEpisodes.Value;
        if (anime.Mean is not null) Mean = anime.Mean.Value;
        if (anime.Status is not null) AiringStatus = anime.Status;
        if (anime.Broadcast is not null) Broadcast = anime.Broadcast;
        if (anime.StartSeason is not null) StartSeason = anime.StartSeason;
        RaiseAll();
    }

    /// <summary>Sets the user's list entry (null = not on list). Returns true if the status changed.</summary>
    public bool ApplyListStatus(AnimeListStatus? status)
    {
        var oldStatus = MyStatus;
        MyStatus = status?.Status;
        MyEpisodes = status?.NumEpisodesWatched ?? 0;
        MyScore = status?.Score ?? 0;
        IsRewatching = status?.IsRewatching ?? false;
        UpdatedAt = status?.UpdatedAt;
        RaiseAll();
        return oldStatus != MyStatus;
    }

    private void RaiseAll() => Raise(
        nameof(Title), nameof(EnglishTitle), nameof(ImageUri), nameof(MediaType), nameof(MediaTypeText),
        nameof(NumEpisodes), nameof(Mean), nameof(AiringStatus), nameof(MyStatus), nameof(MyEpisodes),
        nameof(MyScore), nameof(IsRewatching), nameof(UpdatedAt), nameof(IsOnList), nameof(ProgressText),
        nameof(EpisodesTotalText), nameof(BadgeLine1), nameof(BadgeLine2), nameof(BadgeLine3), nameof(HasBadge));
}
