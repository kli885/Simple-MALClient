using System.Text.Json;
using SimpleMALClient.Core.Api;

namespace SimpleMALClient.Core.Caching;

/// <summary>A saved copy of something downloaded earlier, and when it was downloaded.</summary>
public sealed record Cached<T>(DateTime SavedAt, T Data)
{
    public bool IsYoungerThan(TimeSpan age) => DateTime.UtcNow - SavedAt < age;
}

/// <summary>
/// Saves downloaded data as JSON files, so the app can show it straight away next time. Keys are relative
/// paths such as "browse/top-all" and become file names. It's only ever a copy: a missing, damaged or
/// unwritable file just means the data is downloaded again, so nothing here throws for those.
/// </summary>
public sealed class DiskCache(string folder)
{
    /// <summary>Raise this when a change to the models means old files shouldn't be used any more.</summary>
    private const int FormatVersion = 1;

    private sealed record Envelope<T>(int Version, DateTime SavedAt, T? Data);

    // Runs file work off the UI thread: writes and deletes one at a time in the order asked, reads in between.
    // A queue rather than a lock, so the UI never has to wait for the disk.
    private readonly ConcurrentExclusiveSchedulerPair _queue = new();
    private int _generation;

    /// <summary>
    /// Goes up whenever something is cleared. Note it before starting a download and pass it to Write, so a
    /// download that was already running when the user signed out isn't saved afterwards.
    /// </summary>
    public int Generation => Volatile.Read(ref _generation);

    public Task<Cached<T>?> ReadAsync<T>(string key) where T : class => Run(_queue.ConcurrentScheduler, () =>
    {
        try
        {
            using var stream = File.OpenRead(PathOf(key));
            var saved = JsonSerializer.Deserialize<Envelope<T>>(stream, MalJson.Options);
            return saved is { Version: FormatVersion, Data: { } data } ? new Cached<T>(saved.SavedAt, data) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    });

    /// <summary>Saves in the background, one file at a time in the order asked. Don't change data afterwards.</summary>
    /// <param name="savedAt">When the data was downloaded (UTC), if not just now.</param>
    public Task Write<T>(string key, T data, int generation, DateTime? savedAt = null) where T : class
    {
        var envelope = new Envelope<T>(FormatVersion, savedAt ?? DateTime.UtcNow, data);
        return Run(_queue.ExclusiveScheduler, () => WriteNow(key, envelope, generation));
    }

    private bool WriteNow<T>(string key, Envelope<T> envelope, int generation)
    {
        if (generation != Generation) return false;
        try
        {
            var path = PathOf(key);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Write a separate file and swap it in, so closing the app halfway can't leave half a file.
            File.WriteAllBytes(path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(envelope, MalJson.Options));
            File.Move(path + ".tmp", path, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false; // it's downloaded again next time
        }
    }

    /// <summary>Deletes everything, or just one folder of keys (e.g. "browse"). Gives false if a file couldn't be deleted.</summary>
    public Task<bool> ClearAsync(string? subfolder = null)
    {
        // Straight away, so writes already waiting are skipped. One in progress finishes first, then is deleted.
        Interlocked.Increment(ref _generation);
        return Run(_queue.ExclusiveScheduler, () =>
        {
            try
            {
                var path = subfolder is null ? folder : Path.Combine(folder, subfolder);
                if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        });
    }

    public Task<long> GetSizeAsync() => Run(_queue.ConcurrentScheduler, () =>
    {
        try
        {
            var root = new DirectoryInfo(folder);
            return root.Exists ? root.EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    });

    private static Task<T> Run<T>(TaskScheduler scheduler, Func<T> work) =>
        Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.DenyChildAttach, scheduler);

    private string PathOf(string key) => Path.Combine(folder, key + ".json");
}
