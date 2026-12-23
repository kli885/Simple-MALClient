using System.Net;

namespace SimpleMALClient.Core.Api;

/// <summary>
/// AniList's public GraphQL API (https://docs.anilist.co), used for what MAL doesn't have: which episode
/// airs when, and where to watch. Public queries need no account or key. Each result carries the
/// MAL ID, so the rest of the app keeps working with MAL titles.
/// </summary>
public sealed class AniListClient(HttpClient http)
{
    private const string Endpoint = "https://graphql.anilist.co";

    private const string ScheduleQuery = """
        query ($from: Int, $to: Int, $page: Int) {
          Page(page: $page, perPage: 50) {
            pageInfo { hasNextPage }
            airingSchedules(airingAt_greater: $from, airingAt_lesser: $to, sort: TIME) {
              episode
              airingAt
              media {
                id
                idMal
                title { romaji english }
                format
                countryOfOrigin
                isAdult
                popularity
                episodes
                coverImage { large }
                externalLinks { site type }
              }
            }
          }
        }
        """;

    /// <summary>Every episode airing from <paramref name="from"/> (inclusive) to <paramref name="to"/> (exclusive).</summary>
    public async Task<List<AiringEpisode>> GetAiringScheduleAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        var results = new List<AiringEpisode>();
        for (var page = 1; ; page++)
        {
            var variables = new { from = from.ToUnixTimeSeconds() - 1, to = to.ToUnixTimeSeconds(), page };
            var data = await QueryAsync<SchedulePage>(ScheduleQuery, variables, ct);
            results.AddRange(data.Page.AiringSchedules);
            if (!data.Page.PageInfo.HasNextPage || page >= 20) break; // a week is normally 2-4 pages
        }
        return results;
    }

    private const string StreamingQuery = """
        query ($id: Int) {
          Media(idMal: $id, type: ANIME) {
            externalLinks { site url type language isDisabled }
          }
        }
        """;

    /// <summary>The official streaming services an anime is on. Empty if AniList doesn't know any.</summary>
    /// <param name="malId">MyAnimeList's ID.</param>
    public async Task<List<StreamingLink>> GetStreamingLinksAsync(int malId, CancellationToken ct)
    {
        MediaResult result;
        try
        {
            result = await QueryAsync<MediaResult>(StreamingQuery, new { id = malId }, ct);
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            return []; // AniList doesn't have this anime
        }

        var links = (result.Media?.ExternalLinks ?? [])
            .Where(l => l is { Type: "STREAMING", IsDisabled: not true } && !string.IsNullOrEmpty(l.Site) &&
                        Uri.TryCreate(l.Url, UriKind.Absolute, out var url) && url.Scheme is "https" or "http")
            .DistinctBy(l => l.Url)
            .ToList();
        // The same service can be listed once per language; only then is the language worth showing.
        return links.Select(l => new StreamingLink(
            links.Count(other => other.Site == l.Site) > 1 && !string.IsNullOrEmpty(l.Language) ? $"{l.Site} ({l.Language})" : l.Site!,
            l.Url!)).ToList();
    }

    private Task<T> QueryAsync<T>(string query, object variables, CancellationToken ct) where T : class =>
        GraphQl.QueryAsync<T>(http, "AniList", Endpoint, query, variables, ct);

    private sealed class MediaResult
    {
        public AniListMedia? Media { get; set; }
    }

    private sealed class SchedulePage
    {
        public SchedulePageBody Page { get; set; } = new();
    }

    private sealed class SchedulePageBody
    {
        public PageInfo PageInfo { get; set; } = new();
        public List<AiringEpisode> AiringSchedules { get; set; } = [];
    }

    private sealed class PageInfo
    {
        public bool HasNextPage { get; set; }
    }
}

/// <summary>One episode on AniList's airing schedule.</summary>
public sealed class AiringEpisode
{
    public int Episode { get; set; }
    /// <summary>Unix time (seconds).</summary>
    public long AiringAt { get; set; }
    public AniListMedia Media { get; set; } = new();

    public DateTimeOffset AiringTime => DateTimeOffset.FromUnixTimeSeconds(AiringAt);
}

public sealed class AniListMedia
{
    /// <summary>AniList's own ID.</summary>
    public int Id { get; set; }
    /// <summary>MyAnimeList's ID, when AniList knows it.</summary>
    public int? IdMal { get; set; }
    public AniListTitle Title { get; set; } = new();
    /// <summary>TV, TV_SHORT, MOVIE, SPECIAL, OVA, ONA, MUSIC</summary>
    public string? Format { get; set; }
    /// <summary>ISO country code: JP, CN (Chinese animation), KR…</summary>
    public string? CountryOfOrigin { get; set; }
    public bool IsAdult { get; set; }
    /// <summary>How many AniList users have it on their list.</summary>
    public int? Popularity { get; set; }
    /// <summary>Total episodes, when known.</summary>
    public int? Episodes { get; set; }
    public AniListImage? CoverImage { get; set; }
    public List<AniListLink>? ExternalLinks { get; set; }

    public string Url => $"https://anilist.co/anime/{Id}";

    /// <summary>Names of the official streaming services it's on, e.g. Crunchyroll, Netflix.</summary>
    public IEnumerable<string> StreamingSites =>
        (ExternalLinks ?? []).Where(l => l.Type == "STREAMING" && !string.IsNullOrEmpty(l.Site)).Select(l => l.Site!).Distinct();
}

public sealed class AniListTitle
{
    public string? Romaji { get; set; }
    public string? English { get; set; }
}

public sealed class AniListImage
{
    public string? Large { get; set; }
}

public sealed class AniListLink
{
    public string? Site { get; set; }
    /// <summary>STREAMING, INFO, SOCIAL</summary>
    public string? Type { get; set; }
    public string? Url { get; set; }
    public string? Language { get; set; }
    public bool? IsDisabled { get; set; }
}

/// <summary>A streaming service and the anime's page on it.</summary>
public sealed record StreamingLink(string Name, string Url);
