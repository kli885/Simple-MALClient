using SimpleMALClient.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace SimpleMALClient.Controls;

/// <summary>
/// Shows a poster in an Image, from the copy saved on disk if there is one; otherwise it's downloaded and saved
/// first. Use <c>controls:PosterImage.Uri</c> on the Image instead of Source.
/// </summary>
public static class PosterImage
{
    public static readonly DependencyProperty UriProperty = DependencyProperty.RegisterAttached(
        "Uri", typeof(Uri), typeof(PosterImage), new PropertyMetadata(null, OnUriChanged));

    public static Uri? GetUri(Image image) => (Uri?)image.GetValue(UriProperty);
    public static void SetUri(Image image, Uri? value) => image.SetValue(UriProperty, value);

    /// <summary>The width it's shown at, so big posters don't take up more memory than needed. 0 = full size. Set before Uri.</summary>
    public static readonly DependencyProperty DecodeWidthProperty = DependencyProperty.RegisterAttached(
        "DecodeWidth", typeof(int), typeof(PosterImage), new PropertyMetadata(0));

    public static int GetDecodeWidth(Image image) => (int)image.GetValue(DecodeWidthProperty);
    public static void SetDecodeWidth(Image image, int value) => image.SetValue(DecodeWidthProperty, value);

    /// <summary>How many posters download at once. The rest wait their turn.</summary>
    private static readonly SemaphoreSlim Downloads = new(8);

    /// <summary>
    /// The posters shown last, oldest first. When a grid changes its number of columns it briefly gives the cards in
    /// view to other titles; without this, their posters would have to load again and pop in late. About 20 MB.
    /// </summary>
    private static readonly OrderedDictionary<(Uri Uri, int Width), BitmapImage> Recent = [];
    private const int MaxRecent = 60;

    private static async void OnUriChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Image image || Equals(e.OldValue, e.NewValue)) return;
        image.Source = null; // cards are reused while scrolling: don't leave the previous title's poster up
        if (e.NewValue is not Uri uri) return;

        var width = GetDecodeWidth(image);
        if (Recent.Remove((uri, width), out var recent))
        {
            Recent.Add((uri, width), recent); // now the newest
            image.Source = recent;
            return;
        }

        var posters = AppServices.Posters;
        var path = posters.Find(uri);
        if (path is not null)
        {
            _ = posters.MarkSeenAsync(path);
        }
        else
        {
            await Downloads.WaitAsync();
            try
            {
                if (!Equals(GetUri(image), uri)) return; // scrolled past while waiting
                path = await posters.DownloadAsync(uri);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidDataException or IOException or UnauthorizedAccessException)
            {
                // Couldn't be downloaded or saved. Below, WinUI gets to try the address itself.
            }
            finally
            {
                Downloads.Release();
            }
            if (!Equals(GetUri(image), uri)) return;
        }

        var bitmap = new BitmapImage();
        if (width > 0)
        {
            bitmap.DecodePixelType = DecodePixelType.Logical;
            bitmap.DecodePixelWidth = width;
        }
        bitmap.UriSource = path is null ? uri : new Uri(path);
        image.Source = bitmap;
        if (path is null) return; // it may not have worked, so try again next time
        Recent[(uri, width)] = bitmap;
        if (Recent.Count > MaxRecent) Recent.RemoveAt(0);
    }
}
