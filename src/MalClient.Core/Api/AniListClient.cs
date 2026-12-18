using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace MalClient.Core.Api;

/// <summary>
/// AniList's public GraphQL API (https://docs.anilist.co), used only for the airing schedule: MAL has no
/// "which episode airs when" data. Public queries need no account or key. Each result carries the
/// MAL ID, so the rest of the app keeps working with MAL titles.
/// </summary>
public sealed class AniListClient(HttpClient http)
{
    private const string Endpoint = "https://graphql.anilist.co";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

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

    private async Task<T> QueryAsync<T>(string query, object variables, CancellationToken ct) where T : class
    {
        for (var attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
            {
                Content = JsonContent.Create(new { query, variables }),
            };
            request.Headers.Accept.ParseAdd("application/json");
            using var response = await http.SendAsync(request, ct);

            // AniList allows about 30 requests a minute and says how long to wait when you go over.
            if (response.StatusCode == HttpStatusCode.TooManyRequests && attempt == 0)
            {
                var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(10);
                await Task.Delay(wait < TimeSpan.FromSeconds(60) ? wait : TimeSpan.FromSeconds(60), ct);
                continue;
            }

            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"AniList returned {(int)response.StatusCode} {response.StatusCode}");

            var body = await response.Content.ReadFromJsonAsync<GraphQlResponse<T>>(Json, ct);
            if (body?.Data is null)
                throw new HttpRequestException($"AniList returned an error: {body?.Errors?.FirstOrDefault()?.Message ?? "no data"}");
            return body.Data;
        }
    }

    private sealed class GraphQlResponse<T> where T : class
    {
        public T? Data { get; set; }
        public List<GraphQlError>? Errors { get; set; }
    }

    private sealed class GraphQlError
    {
        public string? Message { get; set; }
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
}
