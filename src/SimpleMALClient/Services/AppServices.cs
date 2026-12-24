using SimpleMALClient.Core.Api;
using SimpleMALClient.Core.Auth;
using SimpleMALClient.Core.Caching;
using Velopack.Locators;

namespace SimpleMALClient.Services;

/// <summary>App-wide singletons. Kept deliberately simple: one window, one signed-in user.</summary>
public static class AppServices
{
    /// <summary>Must exactly match the "App Redirect URL" registered at myanimelist.net/apiconfig.</summary>
    public const string RedirectUri = "http://localhost:8765/callback";

    /// <summary>
    /// The app's own ID at myanimelist.net/apiconfig, shared by everyone who uses it. It isn't a secret: the app is
    /// registered as a public client, and the ID is visible in the sign-in page's address anyway.
    /// </summary>
    private const string DefaultClientId = "68dc83b612b316d58ecd2c80010f8564";

    /// <summary>The folder next to the portable app's .exe, or null if this isn't the portable app.</summary>
    private static readonly string? PortableFolder =
        VelopackLocator.Current is { IsPortable: true, RootAppDir: { } folder } ? Path.Combine(folder, "data") : null;

    /// <summary>
    /// Settings, sign-in and saved copies: %LOCALAPPDATA%\SimpleMALClient, or "data" next to the portable app's .exe.
    /// </summary>
    public static string DataFolder { get; } = PortableFolder ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SimpleMALClient");

    /// <remarks>
    /// The sign-in is encrypted for one Windows user on one PC. The portable app may move between PCs, so it keeps a
    /// file for each instead of asking people to sign in again every time they switch.
    /// </remarks>
    private static string TokenFile => PortableFolder is null
        ? "token.dat"
        : $"token-{Environment.MachineName}-{Environment.UserName}.dat";

    public static AuthService? Auth { get; private set; }
    public static MalApiClient? Api { get; private set; }
    public static MediaStore Store { get; } = new();
    public static ConnectionMonitor Connection { get; } = new();

    /// <summary>Saved copies of downloads, in DataFolder\cache. Safe to delete at any time.</summary>
    public static DiskCache Cache { get; } = new(Path.Combine(DataFolder, "cache"));

    /// <summary>Saved posters, in DataFolder\posters. Safe to delete at any time.</summary>
    public static PosterCache Posters { get; } = new(Path.Combine(DataFolder, "posters"), CreateHttp());

    public static ListPosterSaver ListPosters { get; } = new(Store);

    // These need no account or key, so they exist even before sign-in.
    /// <summary>For the calendar's airing schedule, and where to watch an anime.</summary>
    public static AniListClient AniList { get; } = new(CreateHttp());
    /// <summary>For playing openings and endings.</summary>
    public static AnimeThemesClient AnimeThemes { get; } = new(CreateHttp());
    /// <summary>For characters and voice actors.</summary>
    public static TenraiClient Tenrai { get; } = new(CreateHttp());

    private static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SimpleMALClient/0.1");
        return http;
    }
    public static string? UserName { get; set; }

    public static MalApiClient RequireApi() =>
        Api ?? throw new InvalidOperationException("AppServices.Initialize hasn't been called.");

    public static void Initialize()
    {
        var clientId = LoadClientId();
        var http = new HttpClient(new ConnectionMonitor.Handler(Connection)) { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SimpleMALClient/0.1");

        Auth = new AuthService(clientId, RedirectUri, new TokenStore(Path.Combine(DataFolder, TokenFile)), http);
        Api = new MalApiClient(Auth, http) { IncludeAdult = AppSettings.Current.ShowAdultContent };
    }

    /// <summary>MAL_CLIENT_ID environment variable, else ClientId.txt next to the .exe, else the app's own ID.</summary>
    private static string LoadClientId()
    {
        var fromEnv = Environment.GetEnvironmentVariable("MAL_CLIENT_ID");
        if (!string.IsNullOrWhiteSpace(fromEnv)) return fromEnv.Trim();

        var file = Path.Combine(AppContext.BaseDirectory, "ClientId.txt");
        if (!File.Exists(file)) return DefaultClientId;
        var text = File.ReadAllText(file).Trim();
        return text.Length > 0 ? text : DefaultClientId;
    }
}
