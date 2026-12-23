namespace SimpleMALClient.Services;

/// <summary>Appends unexpected errors to %LOCALAPPDATA%\SimpleMALClient\crash.log so problems can be reported.</summary>
public static class CrashLog
{
    public static string FilePath => Path.Combine(AppServices.DataFolder, "crash.log");

    public static void Write(Exception? exception)
    {
        if (exception is null) return;
        try
        {
            Directory.CreateDirectory(AppServices.DataFolder);
            File.AppendAllText(FilePath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {exception}\n\n");
        }
        catch
        {
            // Logging must never cause a second crash.
        }
    }
}
