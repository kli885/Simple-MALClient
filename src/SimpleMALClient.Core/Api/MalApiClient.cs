using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using SimpleMALClient.Core.Auth;
using SimpleMALClient.Core.Models;

namespace SimpleMALClient.Core.Api;

public sealed class MalApiException(HttpStatusCode statusCode, string message) : Exception(message)
{
    public HttpStatusCode StatusCode { get; } = statusCode;
}

/// <summary>Typed wrapper around the official MyAnimeList API v2.</summary>
public sealed class MalApiClient(AuthService auth, HttpClient http)
{
    private const string BaseUrl = "https://api.myanimelist.net/v2/";

    // Fields needed to draw a card / calendar entry.
    private const string NodeFields =
        "id,title,main_picture,alternative_titles,media_type,num_episodes,mean,status,start_season,start_date,broadcast,num_list_users,rating";

    private const string ListFields = "list_status," + NodeFields;
    private const string BrowseFields = NodeFields + ",my_list_status";

    // my_list_status only includes priority, tags, comments etc. when they're asked for explicitly.
    private const string DetailFields =
        "id,title,main_picture,alternative_titles,start_date,end_date,synopsis,mean,rank,popularity," +
        "num_list_users,num_scoring_users,media_type,status,genres,num_episodes,start_season," +
        "my_list_status{start_date,finish_date,priority,num_times_rewatched,rewatch_value,tags,comments}," +
        "broadcast,source,average_episode_duration,rating,studios,background,related_anime,related_manga,recommendations," +
        "opening_themes,ending_themes";

    private const string MangaNodeFields =
        "id,title,main_picture,alternative_titles,media_type,num_volumes,num_chapters,mean,status";

    private const string MangaListFields = "list_status," + MangaNodeFields;

    private const string MangaDetailFields =
        "id,title,main_picture,alternative_titles,start_date,end_date,synopsis,mean,rank,popularity," +
        "num_list_users,num_scoring_users,media_type,status,genres,num_volumes,num_chapters," +
        "my_list_status{start_date,finish_date,priority,num_times_reread,reread_value,tags,comments}," +
        "authors{first_name,last_name},serialization{name},background,related_anime,related_manga,recommendations";

    /// <summary>
    /// Whether browse results (search, seasonal, top, suggestions) may include adult (Rx-rated) anime.
    /// The user's own list is never filtered.
    /// </summary>
    public bool IncludeAdult { get; set; }

    // MAL's nsfw=true asks for adult titles. Without it, most endpoints leave out anime MAL marks "not safe",
    // but some Rx (hentai) titles are only marked "may not be safe" and still come back (the airing ranking
    // returned 64 of them), so those are also removed by their rating.
    private string NsfwParam => IncludeAdult ? "&nsfw=true" : "";

    private List<AnimeEntry> Browse(List<AnimeEntry> entries) =>
        IncludeAdult ? entries : entries.Where(e => e.Node.Rating != "rx").ToList();

    /// <summary>The signed-in user's whole anime list, all statuses.</summary>
    public async Task<List<AnimeEntry>> GetMyAnimeListAsync(CancellationToken ct)
    {
        var results = new List<AnimeEntry>();
        string? url = $"{BaseUrl}users/@me/animelist?fields={ListFields}&limit=1000&nsfw=true&sort=list_updated_at";
        while (url is not null)
        {
            var page = await GetAsync<PagedResponse<AnimeEntry>>(url, ct);
            results.AddRange(page.Data);
            url = page.Paging?.Next;
        }
        return results;
    }

    /// <summary>Just the fields a card needs (title, poster, rating, your list entry…), for one anime.</summary>
    public Task<Anime> GetAnimeAsync(int animeId, CancellationToken ct) =>
        GetAsync<Anime>($"{BaseUrl}anime/{animeId}?fields={BrowseFields}", ct);

    /// <summary>The MAL entry that follows this one (relation "sequel"), if any.</summary>
    public async Task<int?> GetSequelIdAsync(int animeId, CancellationToken ct)
    {
        var anime = await GetAsync<Anime>($"{BaseUrl}anime/{animeId}?fields=related_anime", ct);
        return anime.RelatedAnime?.FirstOrDefault(r => r.RelationType == "sequel")?.Node.Id;
    }

    public Task<Anime> GetAnimeDetailsAsync(int animeId, CancellationToken ct) =>
        GetAsync<Anime>($"{BaseUrl}anime/{animeId}?fields={DetailFields}", ct);

    public async Task<List<AnimeEntry>> SearchAnimeAsync(string query, CancellationToken ct) =>
        Browse((await GetAsync<PagedResponse<AnimeEntry>>(
            $"{BaseUrl}anime?q={Uri.EscapeDataString(query)}&limit=100&fields={BrowseFields}{NsfwParam}", ct)).Data);

    /// <param name="rankingType">all, airing, upcoming, tv, ova, movie, special, bypopularity, favorite</param>
    public async Task<List<AnimeEntry>> GetRankingAsync(string rankingType, CancellationToken ct) =>
        Browse((await GetAsync<PagedResponse<AnimeEntry>>(
            $"{BaseUrl}anime/ranking?ranking_type={rankingType}&limit=500&fields={BrowseFields}{NsfwParam}", ct)).Data);

    /// <param name="season">winter, spring, summer, fall</param>
    public async Task<List<AnimeEntry>> GetSeasonalAnimeAsync(int year, string season, CancellationToken ct) =>
        Browse((await GetAsync<PagedResponse<AnimeEntry>>(
            $"{BaseUrl}anime/season/{year}/{season}?sort=anime_num_list_users&limit=500&fields={BrowseFields}{NsfwParam}", ct)).Data);

    /// <summary>
    /// Every anime MAL lists as currently airing, from any start season (long runners like One Piece
    /// included). The "airing" ranking is the only endpoint that covers them all: the seasonal one
    /// only has shows that started that season. Unscored shows are included, at the end.
    /// </summary>
    public async Task<List<AnimeEntry>> GetAiringAnimeAsync(CancellationToken ct)
    {
        var results = new List<AnimeEntry>();
        string? url = $"{BaseUrl}anime/ranking?ranking_type=airing&limit=500&fields={BrowseFields}{NsfwParam}";
        while (url is not null)
        {
            var page = await GetAsync<PagedResponse<AnimeEntry>>(url, ct);
            results.AddRange(page.Data);
            url = page.Paging?.Next;
        }
        return Browse(results.Where(e => e.Node.Status == "currently_airing").ToList());
    }

    /// <summary>MAL's personalised suggestions for the signed-in user.</summary>
    public async Task<List<AnimeEntry>> GetSuggestionsAsync(CancellationToken ct) =>
        Browse((await GetAsync<PagedResponse<AnimeEntry>>(
            $"{BaseUrl}anime/suggestions?limit=100&fields={BrowseFields}{NsfwParam}", ct)).Data);

    public Task<MalUser> GetMyUserAsync(CancellationToken ct) => GetAsync<MalUser>($"{BaseUrl}users/@me", ct);

    /// <summary>Adds or updates the anime on the user's list and returns the saved entry.</summary>
    public async Task<AnimeListStatus> UpdateMyAnimeListStatusAsync(int animeId, AnimeListUpdate update, CancellationToken ct)
    {
        var form = update.ToForm().ToList();
        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Patch,
            $"{BaseUrl}anime/{animeId}/my_list_status") { Content = new FormUrlEncodedContent(form) }, ct);
        return (await response.Content.ReadFromJsonAsync<AnimeListStatus>(MalJson.Options, ct))!;
    }

    public async Task RemoveAnimeFromMyListAsync(int animeId, CancellationToken ct)
    {
        try
        {
            using var _ = await SendAsync(() => new HttpRequestMessage(HttpMethod.Delete,
                $"{BaseUrl}anime/{animeId}/my_list_status"), ct);
        }
        catch (MalApiException e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            // Already not on the list; that's the outcome we wanted.
        }
    }

    // ---- Manga ----

    /// <summary>The signed-in user's whole manga list, all statuses.</summary>
    public async Task<List<MangaEntry>> GetMyMangaListAsync(CancellationToken ct)
    {
        var results = new List<MangaEntry>();
        string? url = $"{BaseUrl}users/@me/mangalist?fields={MangaListFields}&limit=1000&nsfw=true&sort=list_updated_at";
        while (url is not null)
        {
            var page = await GetAsync<PagedResponse<MangaEntry>>(url, ct);
            results.AddRange(page.Data);
            url = page.Paging?.Next;
        }
        return results;
    }

    public Task<Manga> GetMangaDetailsAsync(int mangaId, CancellationToken ct) =>
        GetAsync<Manga>($"{BaseUrl}manga/{mangaId}?fields={MangaDetailFields}", ct);

    /// <summary>Adds or updates the manga on the user's list and returns the saved entry.</summary>
    public async Task<MangaListStatus> UpdateMyMangaListStatusAsync(int mangaId, MangaListUpdate update, CancellationToken ct)
    {
        var form = update.ToForm().ToList();
        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Patch,
            $"{BaseUrl}manga/{mangaId}/my_list_status") { Content = new FormUrlEncodedContent(form) }, ct);
        return (await response.Content.ReadFromJsonAsync<MangaListStatus>(MalJson.Options, ct))!;
    }

    public async Task RemoveMangaFromMyListAsync(int mangaId, CancellationToken ct)
    {
        try
        {
            using var _ = await SendAsync(() => new HttpRequestMessage(HttpMethod.Delete,
                $"{BaseUrl}manga/{mangaId}/my_list_status"), ct);
        }
        catch (MalApiException e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
        }
    }

    private async Task<T> GetAsync<T>(string url, CancellationToken ct)
    {
        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, url), ct);
        return (await response.Content.ReadFromJsonAsync<T>(MalJson.Options, ct))!;
    }

    /// <summary>Sends with the current access token, refreshing it once if MAL says it expired.</summary>
    private async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> createRequest, CancellationToken ct)
    {
        var token = await auth.GetAccessTokenAsync(ct);
        var response = await SendWithTokenAsync(createRequest, token, ct);

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            response.Dispose();
            token = await auth.RefreshAsync(token, ct);
            response = await SendWithTokenAsync(createRequest, token, ct);
        }

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            var status = response.StatusCode;
            response.Dispose();
            throw new MalApiException(status, $"MyAnimeList returned {(int)status} {status}: {MalJson.DescribeError(body)}");
        }

        return response;
    }

    private Task<HttpResponseMessage> SendWithTokenAsync(Func<HttpRequestMessage> createRequest, string token, CancellationToken ct)
    {
        var request = createRequest();
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return http.SendAsync(request, ct);
    }
}
