using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SimpleMALClient.Core.Api;
using SimpleMALClient.Core.Models;

namespace SimpleMALClient.Core;

/// <summary>An opening or ending, and where to play it if AnimeThemes has it.</summary>
/// <param name="Label">e.g. "OP1", "ED2"</param>
/// <param name="Episodes">e.g. "1-12, 14"</param>
public sealed partial record ThemeSong(
    bool IsOpening, string Label, string Title, string? Artist, string? Episodes, PlayableTheme? Media = null)
{
    /// <summary>
    /// MAL's openings then endings, each paired with its video on AnimeThemes, plus any only AnimeThemes has.
    /// The two number and spell songs differently at times, so pairs are made best match first, going by title,
    /// episodes and number together.
    /// </summary>
    public static List<ThemeSong> Combine(Anime anime, IReadOnlyList<PlayableTheme> themes)
    {
        var songs = Side(true, anime.OpeningThemes).Concat(Side(false, anime.EndingThemes)).ToList();

        var pairs =
            from s in Enumerable.Range(0, songs.Count)
            from theme in themes
            where theme.IsOpening == songs[s].IsOpening
            let score = Score(songs[s], theme)
            where score > 0
            orderby score descending
            select (Song: s, Theme: theme);
        var used = new HashSet<PlayableTheme>();
        foreach (var (s, theme) in pairs.ToList())
        {
            if (songs[s].Media is not null || !used.Add(theme)) continue;
            songs[s] = songs[s] with { Media = theme };
        }

        var extra = themes.Where(t => !used.Contains(t) && t.Title.Length > 0).Select(t => new ThemeSong(
            t.IsOpening, (t.IsOpening ? "OP" : "ED") + t.Sequence,
            string.IsNullOrEmpty(t.Group) ? t.Title : $"{t.Title} ({t.Group})", NullIfEmpty(t.Artist), NullIfEmpty(t.Episodes), t));
        // OrderBy keeps the order within openings and within endings as it was.
        return songs.Concat(extra).OrderBy(s => !s.IsOpening).ToList();
    }

    private static IEnumerable<ThemeSong> Side(bool isOpening, List<ThemeText>? texts) =>
        (texts ?? []).Where(t => !string.IsNullOrWhiteSpace(t.Text)).Select(t => Parse(isOpening, t.Text));

    // #1: "Yuusha (勇者)" by YOASOBI (eps 1-16)       The number, artist and episodes can each be missing.
    // People type these in, so it also allows for slips: R1: without the #, "Title", by …, "Title"by …, "Title (…") by …
    [GeneratedRegex("""^(?:#?(?<number>\w+):\s*)?"(?<title>.+)"[),]*(?:\s*by\s+(?<artist>.+?))?(?:\s+\(eps?\.?\s*(?<episodes>[^()]+)\))?$""")]
    private static partial Regex MalText();

    /// <summary>A trailing "(…)" with Japanese (or other non-Latin) writing in it.</summary>
    [GeneratedRegex("""\s*\([^()]*[\u3000-\u9FFF\uAC00-\uD7AF\uFF00-\uFFEF][^()]*\)$""")]
    private static partial Regex NativeName();

    internal static ThemeSong Parse(bool isOpening, string text)
    {
        var kind = isOpening ? "OP" : "ED";
        var match = MalText().Match(text.Trim());
        if (!match.Success) return new ThemeSong(isOpening, kind, text.Trim(), null, null);

        var number = match.Groups["number"].Value.TrimStart('0');
        return new ThemeSong(
            isOpening,
            // MAL also uses e.g. "R1" (rerun) and "S1" (special).
            number.Length > 0 && !char.IsDigit(number[0]) ? $"{kind} {number}" : kind + number,
            match.Groups["title"].Value.Trim(' ', '"'),
            NullIfEmpty(NativeName().Replace(match.Groups["artist"].Value.Trim(), "")),
            NullIfEmpty(match.Groups["episodes"].Value.Trim()));
    }

    /// <summary>How sure we are that these are the same song used the same way. 0 = they aren't.</summary>
    private static double Score(ThemeSong song, PlayableTheme theme)
    {
        var title = Similarity(Simplify(NativeName().Replace(song.Title, "")), Simplify(theme.Title));
        var sameNumber = song.Label == (song.IsOpening ? "OP" : "ED") + theme.Sequence ||
                         (song.Label.Length == 2 && theme.Sequence == 1);
        var sameStart = FirstEpisode(song.Episodes) is { } a && a == FirstEpisode(theme.Episodes);

        // A title that's spelled quite differently still counts when everything else agrees.
        if (title < 0.75 && !(title >= 0.4 && sameNumber && sameStart)) return 0;
        return title + (sameStart ? 0.3 : 0) + (sameNumber ? 0.2 : 0) + (string.IsNullOrEmpty(theme.Group) ? 0.05 : 0);
    }

    private static int? FirstEpisode(string? episodes) =>
        episodes is not null && int.TryParse(new string(episodes.TakeWhile(char.IsDigit).ToArray()), out var n) ? n : null;

    /// <summary>Only letters and digits, without case or accents.</summary>
    private static string Simplify(string text) => new(text.Normalize(NormalizationForm.FormD)
        .Where(c => char.IsLetterOrDigit(c) && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
        .Select(char.ToLowerInvariant).ToArray());

    /// <summary>1 = the same, 0 = nothing alike: how much of the longer text stays put when turning one into the other.</summary>
    private static double Similarity(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0) return 0;
        var previous = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var current = new int[b.Length + 1];
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                current[j] = Math.Min(Math.Min(current[j - 1], previous[j]) + 1,
                    previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            }
            previous = current;
        }
        return 1 - (double)previous[b.Length] / Math.Max(a.Length, b.Length);
    }

    private static string? NullIfEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;
}
