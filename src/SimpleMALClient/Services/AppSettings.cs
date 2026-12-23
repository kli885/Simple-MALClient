using System.Text.Json;

namespace SimpleMALClient.Services;

/// <summary>Small user preferences saved to %LOCALAPPDATA%\SimpleMALClient\settings.json.</summary>
public sealed class AppSettings
{
    private static readonly string FilePath = Path.Combine(AppServices.DataFolder, "settings.json");

    public static AppSettings Current { get; } = Load();

    public double DetailsPanelWidth { get; set; } = 440;

    /// <summary>Volume of openings and endings, 0 to 1.</summary>
    public double PlayerVolume { get; set; } = 0.5;

    /// <summary>Whether the details panel's "More options" section is open.</summary>
    public bool DetailsMoreOptionsExpanded { get; set; }

    /// <summary>Settings page: allow adult (Rx-rated, 18+) anime in search, seasonal, top and the calendar.</summary>
    public bool ShowAdultContent { get; set; }

    // ---- Calendar (the Filters panel) ----

    /// <summary>popularity, time or title</summary>
    public string CalendarSort { get; set; } = "popularity";

    /// <summary>monday, sunday or today</summary>
    public string CalendarWeekStart { get; set; } = "monday";

    /// <summary>null = whatever Windows uses</summary>
    public bool? Calendar24Hour { get; set; }

    /// <summary>false: only show matching anime. true: hide matching anime.</summary>
    public bool CalendarExclude { get; set; }

    /// <summary>MAL list statuses, plus "none" for "not on my list". Empty = no status filter.</summary>
    public List<string> CalendarStatuses { get; set; } = [];

    /// <summary>MAL media types (tv, ona, ova, special, movie). Empty = no type filter.</summary>
    public List<string> CalendarMediaTypes { get; set; } = ["tv", "ona"];

    /// <summary>Streaming service names as AniList writes them (Crunchyroll, Netflix…). Empty = no filter.</summary>
    public List<string> CalendarStreams { get; set; } = [];

    /// <summary>Hide donghua (AniList's country of origin is China).</summary>
    public bool CalendarHideChinese { get; set; }

    /// <summary>Calendar: show 18+ anime. Only offered (and only takes effect) when ShowAdultContent is on.</summary>
    public bool CalendarShowAdult { get; set; }

    /// <summary>Anime on your list skip the filters.</summary>
    public bool CalendarAlwaysShowMyList { get; set; } = true;

    private static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            // Unreadable settings: fall back to defaults rather than failing to start.
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppServices.DataFolder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Not worth interrupting the user over.
        }
    }
}
