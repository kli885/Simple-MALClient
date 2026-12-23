using SimpleMALClient.Core;
using SimpleMALClient.Core.Api;
using SimpleMALClient.Core.Models;
using SimpleMALClient.ViewModels;

namespace SimpleMALClient.Services;

/// <summary>What the calendar needs to draw one week.</summary>
/// <param name="At">When the oldest part of it was downloaded.</param>
public sealed record CalendarWeek(DateTime At, List<MediaItem> Airing, List<AiringEpisode> Episodes)
{
    public bool IsRecent => DateTime.Now - At < TimeSpan.FromHours(1);
}

// The calendar's saved copies, so a week you've seen before shows straight away, also after a restart.
public sealed partial class MediaStore
{
    private const string CalendarFolder = "calendar";
    private const string AiringKey = CalendarFolder + "/airing";

    private readonly Dictionary<DateTime, CalendarWeek> _calendarWeeks = new();

    /// <summary>The part of a week that's saved per week. The list of airing anime is shared by all weeks.</summary>
    private sealed class SavedWeek
    {
        public List<AiringEpisode> Episodes { get; set; } = [];
        /// <summary>Card data for anime in Episodes that aren't on the airing list, and for sequels.</summary>
        public List<AnimeEntry> Others { get; set; } = [];
        /// <summary>See _sequelOf. Only sequels that were found, so the rest are looked up again.</summary>
        public Dictionary<int, int> Sequels { get; set; } = [];
    }

    private static string WeekKey(DateTime firstDay) => $"{CalendarFolder}/week-{firstDay:yyyy-MM-dd}";

    /// <summary>The last complete copy of a week, however old, or null if there isn't one.</summary>
    public async Task<CalendarWeek?> GetSavedWeekAsync(DateTime firstDay)
    {
        await RestoreMyListAsync(MediaKind.Anime); // for the status badges
        if (_calendarWeeks.TryGetValue(firstDay, out var known)) return known;

        var session = _session;
        var generation = AppServices.Cache.Generation;
        var readAiring = AppServices.Cache.ReadAsync<List<AnimeEntry>>(AiringKey);
        var readWeek = AppServices.Cache.ReadAsync<SavedWeek>(WeekKey(firstDay));
        if (await readAiring is not { } airing || await readWeek is not { } week) return null;
        if (session != _session || generation != AppServices.Cache.Generation) return null;

        FromSavedPage(week.Data.Others);
        foreach (var (id, sequel) in week.Data.Sequels) _sequelOf.TryAdd(id, sequel);
        var at = airing.SavedAt < week.SavedAt ? airing.SavedAt : week.SavedAt;
        return _calendarWeeks[firstDay] =
            new CalendarWeek(at.ToLocalTime(), FromSavedPage(airing.Data), week.Data.Episodes);
    }

    /// <summary>Keeps a fully loaded week for next time. Returns when the oldest part of it was downloaded.</summary>
    /// <param name="generation">Cache.Generation from before loading started.</param>
    public DateTime SaveWeek(DateTime firstDay, List<MediaItem> airing, List<AiringEpisode> episodes, int generation)
    {
        var at = _airingLoadedAt;
        if (_schedules.TryGetValue(firstDay, out var schedule) && schedule.At < at) at = schedule.At;

        var cache = AppServices.Cache;
        if (generation != cache.Generation) return at; // signed out, or the 18+ setting changed, meanwhile
        _calendarWeeks[firstDay] = new CalendarWeek(at, airing, episodes);

        var others = new HashSet<int>();
        var sequels = new Dictionary<int, int>();
        foreach (var malId in episodes.Select(e => e.Media.IdMal).OfType<int>())
        {
            others.Add(malId);
            for (var id = malId; _sequelOf.GetValueOrDefault(id) is int sequel && sequels.TryAdd(id, sequel); id = sequel)
                others.Add(sequel);
        }
        others.ExceptWith(airing.Select(i => i.Id));

        cache.Write(AiringKey, airing.Select(i => i.ToAnimeEntry()).ToList(), generation, at.ToUniversalTime());
        cache.Write(WeekKey(firstDay), new SavedWeek
        {
            Episodes = episodes,
            Others = others.Where(_animeFromMal.Contains).Select(id => _items[(MediaKind.Anime, id)].ToAnimeEntry()).ToList(),
            Sequels = sequels,
        }, generation, at.ToUniversalTime());
        return at;
    }
}
