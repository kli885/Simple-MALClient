namespace SimpleMALClient.Core.Api;

/// <summary>
/// AnimeThemes' public GraphQL API (https://api-docs.animethemes.moe): video and audio of openings and endings.
/// No account or key needed. It's run by volunteers, so ask once per anime and keep the answer.
/// </summary>
public sealed class AnimeThemesClient(HttpClient http)
{
    private const string Endpoint = "https://graphql.animethemes.moe/";

    private const string ThemesQuery = """
        query ($id: Int!) {
          findAnimeByExternalSite(site: MAL, id: [$id]) {
            animethemes {
              type
              sequence
              group { name }
              song { title { romaji } performances { artist { name { main } } } }
              animethemeentries {
                episodes
                nsfw
                spoiler
                videos { nodes { link size audio { link } } }
              }
            }
          }
        }
        """;

    /// <summary>The anime's openings and endings that can be played. Empty if AnimeThemes doesn't have it.</summary>
    /// <param name="malId">MyAnimeList's ID.</param>
    public async Task<List<PlayableTheme>> GetThemesAsync(int malId, CancellationToken ct)
    {
        var result = await GraphQl.QueryAsync<Result>(http, "AnimeThemes", Endpoint, ThemesQuery, new { id = malId }, ct);
        var themes = new List<PlayableTheme>();
        foreach (var theme in (result.FindAnimeByExternalSite ?? []).SelectMany(a => a.Animethemes ?? []))
        {
            // An entry is a version of the theme (new scenes, other episodes…), each with one or more videos.
            // The first of each is the main one.
            if (theme.Type is not ("OP" or "ED") || theme.Animethemeentries?.FirstOrDefault() is not { } entry) continue;
            if (entry.Videos?.Nodes?.FirstOrDefault(v => !string.IsNullOrEmpty(v.Link)) is not { } video) continue;
            themes.Add(new PlayableTheme
            {
                IsOpening = theme.Type == "OP",
                Sequence = theme.Sequence ?? 1,
                Group = theme.Group?.Name,
                Title = theme.Song?.Title?.Romaji ?? "",
                Artist = string.Join(", ", (theme.Song?.Performances ?? [])
                    .Select(p => p.Artist?.Name?.Main).Where(n => !string.IsNullOrEmpty(n)).Distinct()),
                Episodes = entry.Episodes,
                IsAdult = entry.Nsfw == true,
                HasSpoilers = entry.Spoiler == true,
                VideoUrl = video.Link!,
                VideoBytes = video.Size ?? 0,
                AudioUrl = video.Audio?.Link,
            });
        }
        return themes;
    }

    private sealed class Result
    {
        public List<AnimeNode>? FindAnimeByExternalSite { get; set; }
    }

    private sealed class AnimeNode
    {
        public List<ThemeNode>? Animethemes { get; set; }
    }

    private sealed class ThemeNode
    {
        public string? Type { get; set; }
        public int? Sequence { get; set; }
        public GroupNode? Group { get; set; }
        public SongNode? Song { get; set; }
        public List<EntryNode>? Animethemeentries { get; set; }
    }

    private sealed class GroupNode
    {
        public string? Name { get; set; }
    }

    private sealed class SongNode
    {
        public SongTitle? Title { get; set; }
        public List<Performance>? Performances { get; set; }
    }

    private sealed class SongTitle
    {
        public string? Romaji { get; set; }
    }

    private sealed class Performance
    {
        public ArtistNode? Artist { get; set; }
    }

    private sealed class ArtistNode
    {
        public ArtistName? Name { get; set; }
    }

    private sealed class ArtistName
    {
        public string? Main { get; set; }
    }

    private sealed class EntryNode
    {
        public string? Episodes { get; set; }
        public bool? Nsfw { get; set; }
        public bool? Spoiler { get; set; }
        public VideoList? Videos { get; set; }
    }

    private sealed class VideoList
    {
        public List<VideoNode>? Nodes { get; set; }
    }

    private sealed class VideoNode
    {
        public string? Link { get; set; }
        public long? Size { get; set; }
        public AudioNode? Audio { get; set; }
    }

    private sealed class AudioNode
    {
        public string? Link { get; set; }
    }
}

/// <summary>An opening or ending on AnimeThemes, with where to play it. (A record, so equal contents count as equal.)</summary>
public sealed record PlayableTheme
{
    public bool IsOpening { get; set; }
    public int Sequence { get; set; }
    /// <summary>Set for extra sets of themes, e.g. "English Version".</summary>
    public string? Group { get; set; }
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    /// <summary>e.g. "1-12, 14"</summary>
    public string? Episodes { get; set; }
    public bool IsAdult { get; set; }
    public bool HasSpoilers { get; set; }
    public string VideoUrl { get; set; } = "";
    public long VideoBytes { get; set; }
    public string? AudioUrl { get; set; }
}
