using SimpleMALClient.Core.Api;
using SimpleMALClient.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace SimpleMALClient.Controls;

/// <summary>A character and who voices them, in the form the rows need.</summary>
public sealed class CharacterRow(Character character)
{
    public Character Character { get; } = character;
    public Uri? CharacterUri { get; } = ToUri(character.Url);
    public Uri? CharacterImage { get; } = ToUri(character.ImageUrl);

    public string VoiceActorName { get; } = character.VoiceActor?.Name ?? "";
    public string Language { get; } = character.VoiceActor?.Language ?? "";
    public Uri? VoiceActorUri { get; } = ToUri(character.VoiceActor?.Url);
    public Uri? VoiceActorImage { get; } = ToUri(character.VoiceActor?.ImageUrl);

    /// <summary>Null for anything that isn't a web address.</summary>
    private static Uri? ToUri(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" ? uri : null;
}

/// <summary>The details panel's characters and voice actors. Clicking one opens their page on MyAnimeList.</summary>
public sealed partial class CharactersSection : UserControl
{
    private const int RowsAtFirst = 6;

    private List<CharacterRow> _rows = [];

    public CharactersSection()
    {
        InitializeComponent();
    }

    /// <param name="list">Null if there's nothing to show (yet).</param>
    /// <param name="failed">There's nothing to show because it couldn't be downloaded.</param>
    public void Show(CharacterList? list, bool failed, MediaItem item)
    {
        _rows = (list?.Top ?? []).Select(c => new CharacterRow(c)).ToList();
        Visibility = Ui.VisibleIf(_rows.Count > 0 || failed);
        ErrorText.Visibility = Ui.VisibleIf(failed);
        Heading.Text = item.IsAnime ? "Characters & voice actors" : "Characters";

        ShowRows(all: _rows.Count <= RowsAtFirst + 1); // a button that adds a single row would be silly
        AllLink.Visibility = Ui.VisibleIf(list?.Total > _rows.Count);
        AllLink.Content = $"All {list?.Total:N0} on MyAnimeList";
        // The address has the title in it, but MAL accepts anything there.
        AllLink.NavigateUri = new Uri($"{item.MalUrl}/_/characters");
    }

    private void ShowRows(bool all)
    {
        Rows.ItemsSource = all ? _rows : _rows.Take(RowsAtFirst).ToList();
        MoreButton.Visibility = Ui.VisibleIf(!all);
        MoreButton.Content = $"Show {_rows.Count - RowsAtFirst} more";
    }

    private void More_Click(object sender, RoutedEventArgs e) => ShowRows(all: true);
}
