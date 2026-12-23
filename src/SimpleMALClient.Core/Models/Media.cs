namespace SimpleMALClient.Core.Models;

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
    public List<ThemeText>? OpeningThemes { get; set; }
    public List<ThemeText>? EndingThemes { get; set; }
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

/// <summary>An opening or ending as MAL writes it; see <see cref="ThemeSong"/>.</summary>
public sealed class ThemeText
{
    /// <summary>e.g. #1: "Yuusha (勇者)" by YOASOBI (eps 1-16)</summary>
    public string Text { get; set; } = "";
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

/// <summary>List fields anime and manga share. Null fields are left unchanged.</summary>
public abstract class ListUpdateBase
{
    public string? Status { get; set; }
    public int? Score { get; set; }
    /// <summary>"yyyy-MM-dd"; an empty string clears the date.</summary>
    public string? StartDate { get; set; }
    /// <summary>"yyyy-MM-dd"; an empty string clears the date.</summary>
    public string? FinishDate { get; set; }
    /// <summary>0 = Low, 1 = Medium, 2 = High.</summary>
    public int? Priority { get; set; }
    /// <summary>Comma-separated, e.g. "favourites,winter 2024".</summary>
    public string? Tags { get; set; }
    public string? Comments { get; set; }

    internal IEnumerable<KeyValuePair<string, string>> ToForm()
    {
        if (Status is not null) yield return new("status", Status);
        if (Score is not null) yield return new("score", Score.Value.ToString());
        foreach (var field in KindSpecificFields())
            yield return field;
        if (StartDate is not null) yield return new("start_date", StartDate);
        if (FinishDate is not null) yield return new("finish_date", FinishDate);
        if (Priority is not null) yield return new("priority", Priority.Value.ToString());
        if (Tags is not null) yield return new("tags", Tags);
        if (Comments is not null) yield return new("comments", Comments);
    }

    private protected abstract IEnumerable<KeyValuePair<string, string>> KindSpecificFields();

    private protected static string Bool(bool value) => value ? "true" : "false";
}

/// <summary>Fields to change on the user's anime list. Null fields are left unchanged.</summary>
public sealed class AnimeListUpdate : ListUpdateBase
{
    public int? NumWatchedEpisodes { get; set; }
    public bool? IsRewatching { get; set; }
    public int? NumTimesRewatched { get; set; }
    /// <summary>0 = not set, 1 = Very low … 5 = Very high.</summary>
    public int? RewatchValue { get; set; }

    private protected override IEnumerable<KeyValuePair<string, string>> KindSpecificFields()
    {
        // Note: the request field is num_watched_episodes, the response field is num_episodes_watched.
        if (NumWatchedEpisodes is not null) yield return new("num_watched_episodes", NumWatchedEpisodes.Value.ToString());
        if (IsRewatching is not null) yield return new("is_rewatching", Bool(IsRewatching.Value));
        if (NumTimesRewatched is not null) yield return new("num_times_rewatched", NumTimesRewatched.Value.ToString());
        if (RewatchValue is not null) yield return new("rewatch_value", RewatchValue.Value.ToString());
    }
}

/// <summary>Fields to change on the user's manga list. Null fields are left unchanged.</summary>
public sealed class MangaListUpdate : ListUpdateBase
{
    public int? NumVolumesRead { get; set; }
    public int? NumChaptersRead { get; set; }
    public bool? IsRereading { get; set; }
    public int? NumTimesReread { get; set; }
    /// <summary>0 = not set, 1 = Very low … 5 = Very high.</summary>
    public int? RereadValue { get; set; }

    private protected override IEnumerable<KeyValuePair<string, string>> KindSpecificFields()
    {
        if (NumVolumesRead is not null) yield return new("num_volumes_read", NumVolumesRead.Value.ToString());
        if (NumChaptersRead is not null) yield return new("num_chapters_read", NumChaptersRead.Value.ToString());
        if (IsRereading is not null) yield return new("is_rereading", Bool(IsRereading.Value));
        if (NumTimesReread is not null) yield return new("num_times_reread", NumTimesReread.Value.ToString());
        if (RereadValue is not null) yield return new("reread_value", RereadValue.Value.ToString());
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
