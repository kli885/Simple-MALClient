using SimpleMALClient.Core;
using SimpleMALClient.Core.Models;

namespace SimpleMALClient.ViewModels;

/// <summary>
/// One anime or manga as shown in the UI. There is a single instance per (kind, id) (see MediaStore),
/// shared by every page, so an edit in the details panel updates every card showing that title.
/// </summary>
public sealed partial class MediaItem(MediaKind kind, int id) : Bindable
{
    public MediaKind Kind { get; } = kind;
    public int Id { get; } = id;
    public bool IsAnime => Kind == MediaKind.Anime;

    public string Title { get; private set; } = "";
    public string? EnglishTitle { get; private set; }
    public string? JapaneseTitle { get; private set; }
    /// <summary>Other names and abbreviations, e.g. "AoT".</summary>
    public IReadOnlyList<string> Synonyms { get; private set; } = [];
    public Uri? ImageUri { get; private set; }
    public string? MediaType { get; private set; }
    public double Mean { get; private set; }
    /// <summary>How many MAL users have it on their list: MAL's measure of popularity.</summary>
    public int Members { get; private set; }
    /// <summary>Airing status (anime) or publishing status (manga), e.g. "currently_airing".</summary>
    public string? AiringStatus { get; private set; }

    // Anime only
    public int NumEpisodes { get; private set; }
    public Broadcast? Broadcast { get; private set; }
    public AnimeSeason? StartSeason { get; private set; }
    /// <summary>First air date, "yyyy-MM-dd" (Japan date), or just "yyyy" / "yyyy-MM" when MAL doesn't know the day.</summary>
    public string? StartDate { get; private set; }
    /// <summary>MAL's age rating: g, pg, pg_13, r, r+, rx (rx = adult/hentai).</summary>
    public string? Rating { get; private set; }
    public bool IsAdult => Rating == "rx";

    // Manga only
    public int NumChapters { get; private set; }
    public int NumVolumes { get; private set; }

    // The user's list entry
    public string? MyStatus { get; private set; }
    public int MyScore { get; private set; }
    public int MyEpisodes { get; private set; }
    public int MyChapters { get; private set; }
    public int MyVolumes { get; private set; }
    /// <summary>Rewatching (anime) or rereading (manga).</summary>
    public bool IsRepeating { get; private set; }
    public DateTimeOffset? UpdatedAt { get; private set; }

    /// <summary>True while the details panel is showing it, which puts a border around its cards.</summary>
    public bool IsOpen { get => _isOpen; set => Set(ref _isOpen, value); }
    private bool _isOpen;

    public bool IsOnList => MyStatus is not null;
    public string MediaTypeText => Formatting.MediaType(MediaType);

    /// <summary>Progress is counted in episodes for anime and chapters for manga.</summary>
    public int TotalUnits => IsAnime ? NumEpisodes : NumChapters;
    public int MyUnits => IsAnime ? MyEpisodes : MyChapters;
    public string UnitName => IsAnime ? "episode" : "chapter";
    public string TotalUnitsText => TotalUnits > 0 ? TotalUnits.ToString() : "?";
    public string ProgressText => $"{MyUnits}/{TotalUnitsText}";
    public string MalUrl => $"https://myanimelist.net/{(IsAnime ? "anime" : "manga")}/{Id}";

    // The little box in the top-right corner of each card, like Drutol's: status letter, progress, your score.
    // For titles not on your list it shows the MAL average score instead.
    public string BadgeLine1 => IsOnList ? Statuses.Letter(MyStatus) : "";
    public string BadgeLine2 => IsOnList ? ProgressText : Mean > 0 ? $"★ {Mean:0.00}" : "";
    public string BadgeLine3 => IsOnList ? (MyScore > 0 ? MyScore.ToString() : "N/A") : "";
    public bool HasBadge => IsOnList || Mean > 0;

    private string[]? _searchTitles; // worked out on the first search, then kept until the titles change

    /// <summary>True if any one of its titles contains all of these words (from TitleSearch.Words).</summary>
    public bool MatchesSearch(string[] words)
    {
        _searchTitles ??= new[] { Title, EnglishTitle, JapaneseTitle }.Concat(Synonyms)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => TitleSearch.Simplify(t!))
            .Distinct()
            .ToArray();
        return _searchTitles.Any(title => TitleSearch.Matches(title, words));
    }

    /// <summary>Copies whatever fields this response included; absent fields keep their old values.</summary>
    public void ApplyAnime(Anime anime)
    {
        ApplyCommon(anime);
        if (anime.NumEpisodes is not null) NumEpisodes = anime.NumEpisodes.Value;
        if (anime.Broadcast is not null) Broadcast = anime.Broadcast;
        if (anime.StartSeason is not null) StartSeason = anime.StartSeason;
        if (anime.StartDate is not null) StartDate = anime.StartDate;
        if (anime.Rating is not null) Rating = anime.Rating;
        RaiseAll();
    }

    public void ApplyManga(Manga manga)
    {
        ApplyCommon(manga);
        if (manga.NumChapters is not null) NumChapters = manga.NumChapters.Value;
        if (manga.NumVolumes is not null) NumVolumes = manga.NumVolumes.Value;
        RaiseAll();
    }

    private void ApplyCommon(MediaBase media)
    {
        if (!string.IsNullOrEmpty(media.Title)) Title = media.Title;
        if (media.AlternativeTitles is { } alt)
        {
            EnglishTitle = string.IsNullOrWhiteSpace(alt.En) ? null : alt.En;
            // AniList's schedule and copies saved by older versions don't include these.
            if (alt.Ja is not null) JapaneseTitle = alt.Ja;
            if (alt.Synonyms is not null) Synonyms = alt.Synonyms;
        }
        _searchTitles = null;
        var picture = media.MainPicture?.Large ?? media.MainPicture?.Medium;
        if (picture is not null) ImageUri = new Uri(picture);
        if (media.MediaType is not null) MediaType = media.MediaType;
        if (media.Mean is not null) Mean = media.Mean.Value;
        if (media.NumListUsers is not null) Members = media.NumListUsers.Value;
        if (media.Status is not null) AiringStatus = media.Status;
    }

    /// <summary>Sets the user's anime list entry (null = not on list). Returns true if the status changed.</summary>
    public bool ApplyListStatus(AnimeListStatus? status) => SetListEntry(
        status?.Status, status?.Score ?? 0, status?.IsRewatching ?? false, status?.UpdatedAt,
        episodes: status?.NumEpisodesWatched ?? 0, chapters: 0, volumes: 0);

    /// <summary>Sets the user's manga list entry (null = not on list). Returns true if the status changed.</summary>
    public bool ApplyListStatus(MangaListStatus? status) => SetListEntry(
        status?.Status, status?.Score ?? 0, status?.IsRereading ?? false, status?.UpdatedAt,
        episodes: 0, chapters: status?.NumChaptersRead ?? 0, volumes: status?.NumVolumesRead ?? 0);

    /// <summary>The card data and list entry in MAL's format, for saving the list to disk.</summary>
    public AnimeEntry ToAnimeEntry() => new()
    {
        Node = FillCommon(new Anime
        {
            NumEpisodes = NumEpisodes,
            Broadcast = Broadcast,
            StartSeason = StartSeason,
            StartDate = StartDate,
            Rating = Rating,
        }),
        ListStatus = new AnimeListStatus
        {
            Status = MyStatus,
            Score = MyScore,
            NumEpisodesWatched = MyEpisodes,
            IsRewatching = IsRepeating,
            UpdatedAt = UpdatedAt,
        },
    };

    /// <inheritdoc cref="ToAnimeEntry"/>
    public MangaEntry ToMangaEntry() => new()
    {
        Node = FillCommon(new Manga { NumChapters = NumChapters, NumVolumes = NumVolumes }),
        ListStatus = new MangaListStatus
        {
            Status = MyStatus,
            Score = MyScore,
            NumChaptersRead = MyChapters,
            NumVolumesRead = MyVolumes,
            IsRereading = IsRepeating,
            UpdatedAt = UpdatedAt,
        },
    };

    private T FillCommon<T>(T media) where T : MediaBase
    {
        media.Id = Id;
        media.Title = Title;
        media.AlternativeTitles = new AlternativeTitles { En = EnglishTitle, Ja = JapaneseTitle, Synonyms = [.. Synonyms] };
        media.MainPicture = ImageUri is null ? null : new Picture { Large = ImageUri.OriginalString };
        media.MediaType = MediaType;
        media.Mean = Mean;
        media.NumListUsers = Members;
        media.Status = AiringStatus;
        return media;
    }

    private bool SetListEntry(string? status, int score, bool repeating, DateTimeOffset? updatedAt,
        int episodes, int chapters, int volumes)
    {
        var oldStatus = MyStatus;
        MyStatus = status;
        MyScore = score;
        IsRepeating = repeating;
        UpdatedAt = updatedAt;
        MyEpisodes = episodes;
        MyChapters = chapters;
        MyVolumes = volumes;
        RaiseAll();
        return oldStatus != MyStatus;
    }

    private void RaiseAll() => Raise(
        nameof(Title), nameof(EnglishTitle), nameof(ImageUri), nameof(MediaType), nameof(MediaTypeText),
        nameof(Mean), nameof(Members), nameof(AiringStatus), nameof(NumEpisodes), nameof(StartDate), nameof(Rating), nameof(IsAdult), nameof(NumChapters), nameof(NumVolumes),
        nameof(MyStatus), nameof(MyScore), nameof(MyEpisodes), nameof(MyChapters), nameof(MyVolumes),
        nameof(IsRepeating), nameof(UpdatedAt), nameof(IsOnList), nameof(TotalUnits), nameof(MyUnits),
        nameof(TotalUnitsText), nameof(ProgressText), nameof(BadgeLine1), nameof(BadgeLine2),
        nameof(BadgeLine3), nameof(HasBadge));
}
