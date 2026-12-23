using System.Globalization;
using SimpleMALClient.Core.Models;

namespace SimpleMALClient.Core;

public enum MediaKind { Anime, Manga }

/// <summary>The list statuses MAL uses, plus display helpers. Anime and manga differ only in two of them.</summary>
public static class Statuses
{
    public const string Watching = "watching";
    public const string Reading = "reading";
    public const string Completed = "completed";
    public const string OnHold = "on_hold";
    public const string Dropped = "dropped";
    public const string PlanToWatch = "plan_to_watch";
    public const string PlanToRead = "plan_to_read";

    public static readonly string[] Anime = [Watching, Completed, OnHold, Dropped, PlanToWatch];
    public static readonly string[] Manga = [Reading, Completed, OnHold, Dropped, PlanToRead];

    public static string[] For(MediaKind kind) => kind == MediaKind.Anime ? Anime : Manga;

    /// <summary>"watching" or "reading".</summary>
    public static string InProgress(MediaKind kind) => kind == MediaKind.Anime ? Watching : Reading;

    /// <summary>"plan_to_watch" or "plan_to_read".</summary>
    public static string Planned(MediaKind kind) => kind == MediaKind.Anime ? PlanToWatch : PlanToRead;

    public static string Display(string? status) => status switch
    {
        Watching => "Watching",
        Reading => "Reading",
        Completed => "Completed",
        OnHold => "On hold",
        Dropped => "Dropped",
        PlanToWatch => "Plan to watch",
        PlanToRead => "Plan to read",
        _ => "",
    };

    public static string Letter(string? status) => status switch
    {
        Watching => "W",
        Reading => "R",
        Completed => "C",
        OnHold => "H",
        Dropped => "D",
        PlanToWatch or PlanToRead => "P",
        _ => "",
    };
}

public static class Formatting
{
    public static string MediaType(string? type) => type switch
    {
        null or "" or "unknown" => "",
        "tv" => "TV",
        "movie" => "Movie",
        "ova" => "OVA",
        "ona" => "ONA",
        "special" => "Special",
        "tv_special" => "TV Special",
        "music" => "Music",
        "cm" => "CM",
        "pv" => "PV",
        // Manga
        "manga" => "Manga",
        "novel" => "Novel",
        "light_novel" => "Light Novel",
        "one_shot" => "One-shot",
        "doujinshi" => "Doujinshi",
        "manhwa" => "Manhwa",
        "manhua" => "Manhua",
        "oel" => "OEL",
        _ => Humanize(type),
    };

    /// <summary>Airing status (anime) or publishing status (manga).</summary>
    public static string AiringStatus(string? status) => status switch
    {
        "finished_airing" => "Finished airing",
        "currently_airing" => "Currently airing",
        "not_yet_aired" => "Not yet aired",
        "finished" => "Finished",
        "currently_publishing" => "Publishing",
        "not_yet_published" => "Not yet published",
        "on_hiatus" => "On hiatus",
        "discontinued" => "Discontinued",
        _ => Humanize(status),
    };

    public static string Rating(string? rating) => rating switch
    {
        "g" => "G - All Ages",
        "pg" => "PG - Children",
        "pg_13" => "PG-13 - Teens 13 or older",
        "r" => "R - 17+ (violence & profanity)",
        "r+" => "R+ - Mild nudity",
        "rx" => "Rx - Hentai",
        _ => Humanize(rating),
    };

    public static string Season(AnimeSeason? season) =>
        season is null || season.Year == 0 ? "" : $"{Humanize(season.Season)} {season.Year}";

    public static string EpisodeDuration(int? seconds) =>
        seconds is > 0 ? $"{(int)Math.Round(seconds.Value / 60.0)} min per episode" : "";

    public static string ScoreLabel(int score) => score switch
    {
        10 => "10 - Masterpiece",
        9 => "9 - Great",
        8 => "8 - Very good",
        7 => "7 - Good",
        6 => "6 - Fine",
        5 => "5 - Average",
        4 => "4 - Bad",
        3 => "3 - Very bad",
        2 => "2 - Horrible",
        1 => "1 - Appalling",
        _ => "No score",
    };

    public static string Humanize(string? value) =>
        string.IsNullOrEmpty(value) ? "" : CultureInfo.CurrentCulture.TextInfo.ToTitleCase(value.Replace('_', ' '));

    /// <summary>
    /// MAL broadcast times are in Japan time (UTC+9). Converts to the user's local day and time,
    /// which can land on a different weekday.
    /// </summary>
    public static (DayOfWeek Day, TimeOnly? Time)? BroadcastLocal(Broadcast? broadcast)
    {
        if (broadcast?.DayOfTheWeek is null ||
            !Enum.TryParse<DayOfWeek>(broadcast.DayOfTheWeek, ignoreCase: true, out var jstDay))
            return null;

        if (!TimeOnly.TryParseExact(broadcast.StartTime, "HH:mm", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var jstTime))
            return (jstDay, null);

        var jst = TimeSpan.FromHours(9);
        var date = DateTimeOffset.UtcNow.ToOffset(jst).Date;
        while (date.DayOfWeek != jstDay) date = date.AddDays(1);

        var local = new DateTimeOffset(date + jstTime.ToTimeSpan(), jst).ToLocalTime();
        return (local.DayOfWeek, TimeOnly.FromDateTime(local.DateTime));
    }

    public static string BroadcastText(Broadcast? broadcast)
    {
        var local = BroadcastLocal(broadcast);
        if (local is null) return "";
        var (day, time) = local.Value;
        var dayName = CultureInfo.CurrentCulture.DateTimeFormat.GetDayName(day);
        return time is null ? $"{dayName}s" : $"{dayName}s at {time.Value.ToString("t", CultureInfo.CurrentCulture)} (your time)";
    }
}
