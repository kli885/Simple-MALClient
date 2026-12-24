using Velopack;
using Velopack.Sources;

namespace SimpleMALClient.Services;

/// <summary>Gets new versions from the GitHub releases, for both the installed and the portable app.</summary>
public static class Updater
{
    private static readonly UpdateManager Manager =
        new(new GithubSource("https://github.com/kli885/Simple-MALClient", accessToken: null, prerelease: false));

    /// <summary>
    /// Downloads the newest version, if this isn't it. Returns null if there's nothing new, if GitHub can't be
    /// reached, or if the app was started from its build folder, where there's nothing to update.
    /// </summary>
    public static async Task<VelopackAsset?> DownloadAsync()
    {
        if (!Manager.IsInstalled) return null; // also true for the portable app
        try
        {
            if (await Manager.CheckForUpdatesAsync() is not { } update) return null;
            await Manager.DownloadUpdatesAsync(update);
            return update.TargetFullRelease;
        }
        catch (Exception) { return null; } // not worth bothering anyone about; it tries again at the next start
    }

    /// <summary>Installs the update once the app has closed, then opens it again.</summary>
    public static void InstallAfterClosing(VelopackAsset update) => Manager.WaitExitThenApplyUpdates(update);
}
