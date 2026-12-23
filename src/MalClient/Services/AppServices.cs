using MalClient.Core.Api;
using MalClient.Core.Auth;
using MalClient.Core.Caching;

namespace MalClient.Services;

/// <summary>App-wide singletons. Kept deliberately simple: one window, one signed-in user.</summary>
public static class AppServices
{
    /// <summary>Must exactly match the "App Redirect URL" registered at myanimelist.net/apiconfig.</summary>
    public const string RedirectUri = "http://localhost:8765/callback";

    public static string DataFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MalClient");

    public static AuthService? Auth { get; private set; }
    public static MalApiClient? Api { get; private set; }
    public static MediaStore Store { get; } = new();
    public static ConnectionMonitor Connection { get; } = new();

    /// <summary>Saved copies of downloads, in %LOCALAPPDATA%\MalClient\cache. Safe to delete at any time.</summary>
    public static DiskCache Cache { get; } = new(Path.Combine(DataFolder, "cache"));

    /// <summary>Saved posters, in %LOCALAPPDATA%\MalClient\posters. Safe to delete at any time.</summary>
    public static PosterCache Posters { get; } = new(Path.Combine(DataFolder, "posters"), CreateHttp());

    public static ListPosterSaver ListPosters { get; } = new(Store);

    /// <summary>For the calendar's airing schedule. Needs no account or key, so it exists even before sign-in.</summary>
    public static AniListClient AniList { get; } = new(CreateHttp());

    private static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("MalClient/0.1");
        return http;
    }
    public static string? UserName { get; set; }

    public static bool IsConfigured => Auth is not null;

    public static MalApiClient RequireApi() =>
        Api ?? throw new InvalidOperationException("No MyAnimeList Client ID is configured.");

    public static void Initialize()
    {
        var clientId = LoadClientId();
        if (clientId is null) return;

        var http = new HttpClient(new ConnectionMonitor.Handler(Connection)) { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("MalClient/0.1");

        Auth = new AuthService(clientId, RedirectUri, new TokenStore(Path.Combine(DataFolder, "token.dat")), http);
        Api = new MalApiClient(Auth, http) { IncludeAdult = AppSettings.Current.ShowAdultContent };
    }

    /// <summary>MAL_CLIENT_ID environment variable, else ClientId.txt next to the .exe.</summary>
    private static string? LoadClientId()
    {
        var fromEnv = Environment.GetEnvironmentVariable("MAL_CLIENT_ID");
        if (!string.IsNullOrWhiteSpace(fromEnv)) return fromEnv.Trim();

        var file = Path.Combine(AppContext.BaseDirectory, "ClientId.txt");
        if (!File.Exists(file)) return null;
        var text = File.ReadAllText(file).Trim();
        return text.Length > 0 ? text : null;
    }
}
