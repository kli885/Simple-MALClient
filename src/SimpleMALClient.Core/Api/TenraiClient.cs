using System.Net;
using System.Net.Http.Json;
using SimpleMALClient.Core.Models;

namespace SimpleMALClient.Core.Api;

/// <summary>
/// Tenrai (https://api.tenrai.org/documentation), an unofficial API for MyAnimeList's website. Used for the
/// characters and cast, which MAL's own API doesn't have. No account or key needed.
/// </summary>
public sealed class TenraiClient(HttpClient http)
{
    private const string BaseUrl = "https://api.tenrai.org/v1/";
    /// <summary>Long-running shows have over a thousand; the rest are a click away on MyAnimeList.</summary>
    private const int MaxCharacters = 20;

    /// <summary>The main characters first, then the most popular of the others.</summary>
    public async Task<CharacterList> GetCharactersAsync(MediaKind kind, int malId, CancellationToken ct)
    {
        var url = $"{BaseUrl}{(kind == MediaKind.Anime ? "anime" : "manga")}/{malId}/characters";
        using var first = await http.GetAsync(url, ct);
        HttpResponseMessage? second = null;
        if (first.StatusCode == HttpStatusCode.TooManyRequests)
        {
            // It allows 4 requests a second, and says how long to wait when you go over.
            var wait = first.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(2);
            await Task.Delay(wait < TimeSpan.FromSeconds(60) ? wait : TimeSpan.FromSeconds(60), ct);
            second = await http.GetAsync(url, ct);
        }
        using var response = second ?? first;
        if (response.StatusCode == HttpStatusCode.NotFound) return new CharacterList();
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Tenrai returned {(int)response.StatusCode} {response.StatusCode}", null, response.StatusCode);

        var all = (await response.Content.ReadFromJsonAsync<Result>(MalJson.Options, ct))?.Data ?? [];
        return new CharacterList
        {
            Total = all.Count,
            Top = all
                .OrderByDescending(c => c.Role == "Main")
                .ThenByDescending(c => c.Favorites ?? 0)
                .Take(MaxCharacters)
                .Select(c => new Character
                {
                    Name = c.Character.Name,
                    Url = c.Character.Url,
                    ImageUrl = Picture(c.Character),
                    Role = c.Role,
                    VoiceActor = VoiceActor(c),
                }).ToList(),
        };
    }

    /// <summary>The Japanese one, or whichever MAL lists first when there isn't one (e.g. for Chinese shows).</summary>
    private static VoiceActor? VoiceActor(CharacterNode character)
    {
        var voices = character.VoiceActors ?? [];
        return (voices.FirstOrDefault(v => v.Language == "Japanese") ?? voices.FirstOrDefault()) is { } voice
            ? new VoiceActor
            {
                Name = voice.Person.Name,
                Url = voice.Person.Url,
                ImageUrl = Picture(voice.Person),
                Language = voice.Language,
            }
            : null;
    }

    /// <summary>Null when MAL only has its question mark picture.</summary>
    private static string? Picture(PageNode page) =>
        page.Images?.Jpg?.ImageUrl is { } url && !url.Contains("questionmark") ? url : null;

    private sealed class Result
    {
        public List<CharacterNode>? Data { get; set; }
    }

    private sealed class CharacterNode
    {
        public PageNode Character { get; set; } = new();
        public string? Role { get; set; }
        public int? Favorites { get; set; }
        public List<VoiceActorNode>? VoiceActors { get; set; }
    }

    private sealed class VoiceActorNode
    {
        public PageNode Person { get; set; } = new();
        public string? Language { get; set; }
    }

    private sealed class PageNode
    {
        public string Name { get; set; } = "";
        public string? Url { get; set; }
        public ImageSet? Images { get; set; }
    }

    private sealed class ImageSet
    {
        public ImageUrls? Jpg { get; set; }
    }

    private sealed class ImageUrls
    {
        public string? ImageUrl { get; set; }
    }
}

public sealed class CharacterList
{
    /// <summary>How many MAL has, which can be more than are in Top.</summary>
    public int Total { get; set; }
    public List<Character> Top { get; set; } = [];
}

/// <summary>Someone with a page on MAL.</summary>
public class Person
{
    /// <summary>
    /// As MAL writes it: "Elric, Edward". Not turned around, because that's wrong for names that are normally
    /// said family name first ("Monkey D., Luffy").
    /// </summary>
    public string Name { get; set; } = "";
    public string? Url { get; set; }
    public string? ImageUrl { get; set; }
}

public sealed class Character : Person
{
    /// <summary>"Main" or "Supporting"</summary>
    public string? Role { get; set; }
    /// <summary>Always null for manga.</summary>
    public VoiceActor? VoiceActor { get; set; }
}

public sealed class VoiceActor : Person
{
    /// <summary>The language they voice the character in, e.g. "Japanese".</summary>
    public string? Language { get; set; }
}
