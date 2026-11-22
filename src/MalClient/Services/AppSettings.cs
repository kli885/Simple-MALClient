using System.Text.Json;

namespace MalClient.Services;

/// <summary>Small user preferences saved to %LOCALAPPDATA%\MalClient\settings.json.</summary>
public sealed class AppSettings
{
    private static readonly string FilePath = Path.Combine(AppServices.DataFolder, "settings.json");

    public static AppSettings Current { get; } = Load();

    public double DetailsPanelWidth { get; set; } = 440;

    /// <summary>Whether the details panel's "More options" section is open.</summary>
    public bool DetailsMoreOptionsExpanded { get; set; }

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
