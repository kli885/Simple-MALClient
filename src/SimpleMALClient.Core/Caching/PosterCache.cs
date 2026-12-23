using System.Security.Cryptography;
using System.Text;

namespace SimpleMALClient.Core.Caching;

/// <summary>
/// Saves poster images as files, so they show up offline and aren't downloaded twice. A file's "modified" date
/// is when the poster was last seen (or downloaded), which is what DeleteUnseenAsync goes by.
/// </summary>
public sealed class PosterCache(string folder, HttpClient http)
{
    private readonly Dictionary<string, Task<string>> _downloads = new();
    // Held while a finished download is put in place and while clearing, so nothing slips in behind a clear.
    private readonly object _files = new();
    private int _generation;

    /// <summary>The saved file for a poster, or null if there isn't one.</summary>
    public string? Find(Uri poster)
    {
        var path = PathOf(poster);
        return File.Exists(path) ? path : null;
    }

    /// <summary>Notes that a saved poster was shown just now, so it's kept for longer.</summary>
    public Task MarkSeenAsync(string path) => Task.Run(() =>
    {
        try
        {
            // Once a day is precise enough, and saves writing to the disk on every scroll.
            if (DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > TimeSpan.FromDays(1))
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Deleted or in use: it counts as seen the next time it's shown.
        }
    });

    /// <summary>
    /// Downloads a poster unless it's already saved, and gives its file. Asking again for one that's still
    /// downloading waits for that download.
    /// </summary>
    /// <exception cref="HttpRequestException">It couldn't be downloaded.</exception>
    /// <exception cref="TaskCanceledException">It took too long, or the cache was cleared meanwhile.</exception>
    /// <exception cref="InvalidDataException">The server sent something other than an image.</exception>
    /// <exception cref="IOException">It couldn't be saved, e.g. because the disk is full.</exception>
    public Task<string> DownloadAsync(Uri poster)
    {
        var path = PathOf(poster);
        lock (_downloads)
        {
            if (_downloads.TryGetValue(path, out var running)) return running;
            var generation = Volatile.Read(ref _generation);
            var download = Task.Run(async () =>
            {
                try
                {
                    return await DownloadCoreAsync(poster, path, generation).ConfigureAwait(false);
                }
                finally
                {
                    lock (_downloads) _downloads.Remove(path);
                }
            });
            return _downloads[path] = download;
        }
    }

    private async Task<string> DownloadCoreAsync(Uri poster, string path, int generation)
    {
        if (File.Exists(path)) return path;

        using var response = await http.GetAsync(poster).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentType?.MediaType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) != true)
            throw new InvalidDataException($"Not an image: {poster}");
        var bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);

        lock (_files)
        {
            if (generation != _generation) throw new TaskCanceledException("The posters were cleared.");
            Directory.CreateDirectory(folder);
            // Write a separate file and swap it in, so closing the app halfway can't leave half a poster.
            File.WriteAllBytes(path + ".tmp", bytes);
            File.Move(path + ".tmp", path, overwrite: true);
        }
        return path;
    }

    /// <summary>Deletes posters that haven't been seen for a while, except the ones in keep.</summary>
    public Task DeleteUnseenAsync(TimeSpan age, IEnumerable<Uri> keep)
    {
        var keepPaths = keep.Select(PathOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var before = DateTime.UtcNow - age;
        return Task.Run(() => Delete(file => file.LastWriteTimeUtc < before && !keepPaths.Contains(file.FullName)));
    }

    /// <summary>Deletes every poster. Gives false if a file couldn't be deleted.</summary>
    public Task<bool> ClearAsync()
    {
        Interlocked.Increment(ref _generation); // straight away, so downloads still running aren't saved
        return Task.Run(() =>
        {
            lock (_files) return Delete(_ => true);
        });
    }

    private bool Delete(Func<FileInfo, bool> which)
    {
        var all = true;
        foreach (var file in Files())
        {
            try
            {
                if (which(file)) file.Delete();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                all = false;
            }
        }
        return all;
    }

    public Task<long> GetSizeAsync() => Task.Run(() => Files().Sum(f => f.Length));

    private FileInfo[] Files()
    {
        try
        {
            var root = new DirectoryInfo(folder);
            return root.Exists ? root.GetFiles() : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    // A hash, because addresses contain characters that file names can't.
    private string PathOf(Uri poster) => Path.GetFullPath(Path.Combine(
        folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(poster.AbsoluteUri)), 0, 16) + ".img"));
}
