namespace MalClient.Core.Models;

// Shapes returned by the MyAnimeList API v2 (https://myanimelist.net/apiconfig/references/api/v2).
// JSON names are snake_case; see MalJson.Options. Nullable numbers distinguish "not requested" from 0.

/// <summary>Fields anime and manga have in common.</summary>
public abstract class MediaBase
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public Picture? MainPicture { get; set; }
    public AlternativeTitles? AlternativeTitles { get; set; }
    public string? StartDate { get; set; }
    public string? EndDate { get; set; }
    public string? Synopsis { get; set; }
    public double? Mean { get; set; }
    public int? Rank { get; set; }
    public int? Popularity { get; set; }
    public int? NumListUsers { get; set; }
    public int? NumScoringUsers { get; set; }
    public string? MediaType { get; set; }
    /// <summary>Airing status for anime, publishing status for manga.</summary>
    public string? Status { get; set; }
    public List<NamedItem>? Genres { get; set; }
    public string? Background { get; set; }
    public List<RelatedAnime>? RelatedAnime { get; set; }
    public List<RelatedManga>? RelatedManga { get; set; }
}

public sealed class Anime : MediaBase
{
    public AnimeListStatus? MyListStatus { get; set; }
    public int? NumEpisodes { get; set; }
    public AnimeSeason? StartSeason { get; set; }
    public Broadcast? Broadcast { get; set; }
    public string? Source { get; set; }
    public int? AverageEpisodeDuration { get; set; }
    public string? Rating { get; set; }
    public List<NamedItem>? Studios { get; set; }
    public List<AnimeRecommendation>? Recommendations { get; set; }
}

public sealed class Manga : MediaBase
{
    public MangaListStatus? MyListStatus { get; set; }
    public int? NumVolumes { get; set; }
    public int? NumChapters { get; set; }
    public List<MangaAuthor>? Authors { get; set; }
    public List<MangaSerialization>? Serialization { get; set; }
    public List<MangaRecommendation>? Recommendations { get; set; }
}

public sealed class Picture
{
    public string? Medium { get; set; }
    public string? Large { get; set; }
}

public sealed class AlternativeTitles
{
    public List<string>? Synonyms { get; set; }
    public string? En { get; set; }
    public string? Ja { get; set; }
}

public sealed class NamedItem
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public sealed class AnimeSeason
{
    public int Year { get; set; }
    public string Season { get; set; } = "";
}

public sealed class Broadcast
{
    /// <summary>"monday" … "sunday" or "other". Times are Japan Standard Time.</summary>
    public string? DayOfTheWeek { get; set; }
    /// <summary>"HH:mm" in JST, may be missing.</summary>
    public string? StartTime { get; set; }
}

public sealed class RelatedAnime
{
    public Anime Node { get; set; } = new();
    public string? RelationType { get; set; }
    public string? RelationTypeFormatted { get; set; }
}

public sealed class RelatedManga
{
    public Manga Node { get; set; } = new();
    public string? RelationType { get; set; }
    public string? RelationTypeFormatted { get; set; }
}

public sealed class AnimeRecommendation
{
    public Anime Node { get; set; } = new();
    public int NumRecommendations { get; set; }
}

public sealed class MangaRecommendation
{
    public Manga Node { get; set; } = new();
    public int NumRecommendations { get; set; }
}

public sealed class MangaAuthor
{
    public PersonName Node { get; set; } = new();
    /// <summary>e.g. "Story", "Art", "Story &amp; Art".</summary>
    public string? Role { get; set; }
}

public sealed class PersonName
{
    public int Id { get; set; }
    public string? FirstName { get; set; }
    public string? LastName { get; set; }

    public string FullName => string.Join(" ", new[] { FirstName, LastName }.Where(s => !string.IsNullOrWhiteSpace(s)));
}

public sealed class MangaSerialization
{
    public NamedItem Node { get; set; } = new();
}

/// <summary>The signed-in user's entry for an anime.</summary>
public sealed class AnimeListStatus
{
    public string? Status { get; set; }
    public int Score { get; set; }
    public int NumEpisodesWatched { get; set; }
    public bool IsRewatching { get; set; }
    public string? StartDate { get; set; }
    public string? FinishDate { get; set; }
    public int Priority { get; set; }
    public int NumTimesRewatched { get; set; }
    public int RewatchValue { get; set; }
    public List<string>? Tags { get; set; }
    public string? Comments { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}

/// <summary>The signed-in user's entry for a manga.</summary>
public sealed class MangaListStatus
{
    public string? Status { get; set; }
    public int Score { get; set; }
    public int NumVolumesRead { get; set; }
    public int NumChaptersRead { get; set; }
    public bool IsRereading { get; set; }
    public string? StartDate { get; set; }
    public string? FinishDate { get; set; }
    public int Priority { get; set; }
    public int NumTimesReread { get; set; }
    public int RereadValue { get; set; }
    public List<string>? Tags { get; set; }
    public string? Comments { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}

/// <summary>Fields to change on the user's anime list. Null fields are left unchanged.</summary>
public sealed class AnimeListUpdate
{
    public string? Status { get; set; }
    public int? Score { get; set; }
    public int? NumWatchedEpisodes { get; set; }
    public bool? IsRewatching { get; set; }

    internal IEnumerable<KeyValuePair<string, string>> ToForm()
    {
        if (Status is not null) yield return new("status", Status);
        if (Score is not null) yield return new("score", Score.Value.ToString());
        // Note: the request field is num_watched_episodes, the response field is num_episodes_watched.
        if (NumWatchedEpisodes is not null) yield return new("num_watched_episodes", NumWatchedEpisodes.Value.ToString());
        if (IsRewatching is not null) yield return new("is_rewatching", IsRewatching.Value ? "true" : "false");
    }
}

/// <summary>Fields to change on the user's manga list. Null fields are left unchanged.</summary>
public sealed class MangaListUpdate
{
    public string? Status { get; set; }
    public int? Score { get; set; }
    public int? NumVolumesRead { get; set; }
    public int? NumChaptersRead { get; set; }
    public bool? IsRereading { get; set; }

    internal IEnumerable<KeyValuePair<string, string>> ToForm()
    {
        if (Status is not null) yield return new("status", Status);
        if (Score is not null) yield return new("score", Score.Value.ToString());
        if (NumVolumesRead is not null) yield return new("num_volumes_read", NumVolumesRead.Value.ToString());
        if (NumChaptersRead is not null) yield return new("num_chapters_read", NumChaptersRead.Value.ToString());
        if (IsRereading is not null) yield return new("is_rereading", IsRereading.Value ? "true" : "false");
    }
}

/// <summary>One row of any anime listing (user list, search, ranking, seasonal, suggestions).</summary>
public sealed class AnimeEntry
{
    public Anime Node { get; set; } = new();
    /// <summary>Only present on the user's list endpoint.</summary>
    public AnimeListStatus? ListStatus { get; set; }
    /// <summary>Only present on the ranking endpoint.</summary>
    public RankingInfo? Ranking { get; set; }
}

/// <summary>One row of the user's manga list.</summary>
public sealed class MangaEntry
{
    public Manga Node { get; set; } = new();
    public MangaListStatus? ListStatus { get; set; }
}

public sealed class RankingInfo
{
    public int Rank { get; set; }
}

public sealed class Paging
{
    public string? Previous { get; set; }
    public string? Next { get; set; }
}

public sealed class PagedResponse<T>
{
    public List<T> Data { get; set; } = new();
    public Paging? Paging { get; set; }
}

public sealed class MalUser
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Picture { get; set; }
}
