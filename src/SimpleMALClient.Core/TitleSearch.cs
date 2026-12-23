using System.Globalization;
using System.Text;

namespace SimpleMALClient.Core;

/// <summary>
/// Forgiving title matching: ignores capitals, accents and punctuation, and the words can be in any order.
/// "steinsgate", "steins gate" and "gate stein" all find "Steins;Gate".
/// </summary>
public static class TitleSearch
{
    /// <summary>Lower case, no accents, and one space for each run of anything that isn't a letter or digit.</summary>
    public static string Simplify(string text)
    {
        var result = new StringBuilder(text.Length);
        // FormKD splits "é" into "e" + accent, and turns full-width "Ａ" into "A".
        foreach (var c in text.Normalize(NormalizationForm.FormKD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c)) result.Append(char.ToLowerInvariant(c));
            else if (result.Length > 0 && result[^1] != ' ') result.Append(' ');
        }
        return result.ToString().TrimEnd();
    }

    /// <summary>The words to look for. Empty if nothing searchable was typed.</summary>
    public static string[] Words(string query) =>
        Simplify(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>True if every word is somewhere in the title.</summary>
    /// <param name="title">A title that has been through Simplify.</param>
    /// <param name="words">From Words.</param>
    public static bool Matches(string title, string[] words) =>
        words.All(word => title.Contains(word, StringComparison.Ordinal) || MatchesAcrossSpaces(title, word));

    /// <summary>
    /// Finds "rezero" in "re zero". Only from the start of a word, or "one" would find "so(no ne)ko".
    /// </summary>
    private static bool MatchesAcrossSpaces(string title, string word)
    {
        for (var start = 0; start < title.Length; start++)
        {
            if (start > 0 && title[start - 1] != ' ') continue;
            var matched = 0;
            for (var i = start; i < title.Length && matched < word.Length; i++)
            {
                if (title[i] == ' ') continue;
                if (title[i] != word[matched]) break;
                matched++;
            }
            if (matched == word.Length) return true;
        }
        return false;
    }
}
