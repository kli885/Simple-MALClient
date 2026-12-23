using SimpleMALClient.Core;
using SimpleMALClient.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace SimpleMALClient.Controls;

/// <summary>
/// The details panel's openings and endings, with buttons to listen or watch. The player appears under the song
/// you press; nothing is downloaded from AnimeThemes' video and audio servers before that.
/// </summary>
public sealed partial class ThemeSongsSection : UserControl
{
    private const int RowsAtFirst = 4;

    private const string AudioGlyph = "\uE8D6";
    private const string VideoGlyph = "\uE714";
    private const string StopGlyph = "\uE71A";

    /// <summary>A song's row, and the buttons that turn into "stop" while it plays.</summary>
    private sealed record Row(ThemeSong Song, FrameworkElement Element, Button? AudioButton, Button? VideoButton);

    private readonly SynchronizationContext _ui = SynchronizationContext.Current!;
    private readonly List<Row> _rows = [];
    private List<ThemeSong> _songs = [];
    private bool _showAllOpenings;
    private bool _showAllEndings;

    // While something is playing:
    private MediaPlayer? _player;
    private MediaPlayerElement? _playerElement;
    /// <summary>What goes under the song's row: the player, or a message that it couldn't be played.</summary>
    private FrameworkElement? _playerPanel;
    private string? _playingUrl;

    public ThemeSongsSection()
    {
        InitializeComponent();
    }

    // ---- The list ----

    /// <param name="mediaFailed">AnimeThemes couldn't be reached, so the songs can't be played.</param>
    public void Show(List<ThemeSong> songs, bool mediaFailed)
    {
        Visibility = Ui.VisibleIf(songs.Count > 0);
        SourceText.Text = mediaFailed ? "Couldn't reach AnimeThemes, so these can't be played right now." : "Video and audio from AnimeThemes";
        SourceText.Visibility = Ui.VisibleIf(mediaFailed || songs.Any(s => s.Media is not null));

        // Same songs as before (a saved copy was just refreshed): leave the rows, and what's playing, alone.
        if (_songs.SequenceEqual(songs)) return;
        _songs = songs;
        if (_playingUrl is null) _showAllOpenings = _showAllEndings = false;
        BuildRows();
    }

    private void BuildRows()
    {
        // The player can only be in one place at a time, so take it out before its row is replaced.
        RemovePlayerPanel();
        _rows.Clear();
        BuildGroup(OpeningsGroup, OpeningRows, _songs.Where(s => s.IsOpening).ToList(), _showAllOpenings,
            () => _showAllOpenings = true);
        BuildGroup(EndingsGroup, EndingRows, _songs.Where(s => !s.IsOpening).ToList(), _showAllEndings,
            () => _showAllEndings = true);

        if (_playingUrl is null) return;
        if (_rows.Find(IsPlaying) is { } row) PlacePlayerPanel(row);
        else Stop(); // the song isn't in the list any more
    }

    private void BuildGroup(StackPanel group, StackPanel rows, List<ThemeSong> songs, bool showAll, Action setShowAll)
    {
        group.Visibility = Ui.VisibleIf(songs.Count > 0);
        rows.Children.Clear();
        showAll |= songs.Count <= RowsAtFirst + 1; // a button that adds a single row would be silly
        foreach (var song in showAll ? songs : songs.Take(RowsAtFirst))
        {
            var row = BuildRow(song);
            _rows.Add(row);
            rows.Children.Add(row.Element);
        }

        if (showAll) return;
        var more = new HyperlinkButton { Content = $"Show {songs.Count - RowsAtFirst} more" };
        more.Click += (_, _) =>
        {
            setShowAll();
            BuildRows();
        };
        rows.Children.Add(more);
    }

    private Row BuildRow(ThemeSong song)
    {
        var grid = new Grid { ColumnSpacing = 8 };
        foreach (var width in new[] { new GridLength(48), new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });

        var secondary = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];
        grid.Children.Add(new TextBlock { Text = song.Label, Foreground = secondary });

        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = song.Title, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        var details = new[]
        {
            song.Artist,
            song.Episodes is null ? null : (song.Episodes.All(char.IsDigit) ? "ep " : "eps ") + song.Episodes,
            song.Media is { HasSpoilers: true } ? "video has spoilers" : null,
            song.Media is { IsAdult: true } ? "18+ video" : null,
        };
        var detailsText = string.Join(" · ", details.Where(d => !string.IsNullOrEmpty(d)));
        text.Children.Add(new TextBlock
        {
            Text = detailsText,
            Visibility = Ui.VisibleIfText(detailsText),
            FontSize = 12,
            Foreground = secondary,
            TextWrapping = TextWrapping.Wrap,
        });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        Button? audio = null, video = null;
        if (song.Media is { } media)
        {
            if (media.AudioUrl is not null) audio = AddButton(2, media.AudioUrl, isVideo: false);
            video = AddButton(3, media.VideoUrl, isVideo: true);
        }
        var row = new Row(song, grid, audio, video);
        UpdateButtons(row);
        return row;

        Button AddButton(int column, string url, bool isVideo)
        {
            var button = new Button
            {
                Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
                Content = new FontIcon { FontSize = 14 },
                VerticalAlignment = VerticalAlignment.Top,
            };
            button.Click += (_, _) =>
            {
                if (_playingUrl == url) Stop();
                else Play(song, url, isVideo);
            };
            Grid.SetColumn(button, column);
            grid.Children.Add(button);
            return button;
        }
    }

    private bool IsPlaying(Row row) => _playingUrl is not null && row.Song.Media is { } media &&
        (media.AudioUrl == _playingUrl || media.VideoUrl == _playingUrl);

    private void UpdateButtons(Row row)
    {
        UpdateButton(row.AudioButton, row.Song.Media?.AudioUrl, AudioGlyph, "Listen", row.Song);
        UpdateButton(row.VideoButton, row.Song.Media?.VideoUrl, VideoGlyph,
            row.Song.Media?.VideoBytes is > 0 and var bytes ? $"Watch ({bytes / 1_000_000.0:0} MB)" : "Watch", row.Song);
    }

    private void UpdateButton(Button? button, string? url, string glyph, string tip, ThemeSong song)
    {
        if (button is null) return;
        var playing = _playingUrl == url;
        ((FontIcon)button.Content).Glyph = playing ? StopGlyph : glyph;
        ToolTipService.SetToolTip(button, playing ? "Stop" : tip);
        AutomationProperties.SetName(button, $"{(playing ? "Stop" : tip.Split(' ')[0])} {song.Label} {song.Title}"); // for screen readers
    }

    // ---- Playing ----

    private void Play(ThemeSong song, string url, bool isVideo)
    {
        Stop();
        _playingUrl = url;

        var player = _player = new MediaPlayer { Volume = AppSettings.Current.PlayerVolume, AutoPlay = true };
        // The player raises its events on its own threads.
        player.MediaFailed += (_, e) => _ui.Post(_ =>
        {
            if (_player == player) ShowPlayError(url, e.Error);
        }, null);
        player.MediaEnded += (_, _) => _ui.Post(_ =>
        {
            if (_player == player) Stop();
        }, null);

        var source = new MediaPlaybackItem(MediaSource.CreateFromUri(new Uri(url)));
        // For Windows' own media controls (volume flyout, media keys).
        var display = source.GetDisplayProperties();
        display.Type = MediaPlaybackType.Music;
        display.MusicProperties.Title = song.Title;
        display.MusicProperties.Artist = song.Artist ?? "";
        source.ApplyDisplayProperties(display);
        player.Source = source;

        var element = new MediaPlayerElement
        {
            AreTransportControlsEnabled = true,
            TransportControls = new MediaTransportControls
            {
                IsCompact = true,
                IsZoomButtonVisible = false,
                ShowAndHideAutomatically = isVideo,
            },
        };
        element.SetMediaPlayer(player);
        _playerElement = element;
        _playerPanel = isVideo ? BuildVideoPanel(element) : element;

        if (_rows.Find(IsPlaying) is not { } row) return;
        PlacePlayerPanel(row);
        UpdateButtons(row);
        _playerPanel.Loaded += BringIntoView;

        static void BringIntoView(object sender, RoutedEventArgs e)
        {
            var panel = (FrameworkElement)sender;
            panel.Loaded -= BringIntoView; // only the first time: it's loaded again after full screen, for example
            panel.StartBringIntoView();
        }
    }

    /// <summary>The video with a full screen button on top, since WinUI's player doesn't have one.</summary>
    private static Grid BuildVideoPanel(MediaPlayerElement element)
    {
        var panel = new Grid();
        panel.Children.Add(element);
        // Keep the 16:9 shape as the details panel is resized (CSS: aspect-ratio).
        panel.SizeChanged += (_, e) =>
        {
            if (e.NewSize.Width != e.PreviousSize.Width) panel.Height = e.NewSize.Width * 9 / 16;
        };

        var button = new Button
        {
            Content = new FontIcon { FontSize = 14, Glyph = "\uE740" },
            Background = (Brush)Application.Current.Resources["CardOverlayBrush"],
            BorderThickness = new Thickness(0),
            Margin = new Thickness(8),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
        };
        ToolTipService.SetToolTip(button, "Full screen (or double-click the video). Esc to leave.");
        AutomationProperties.SetName(button, "Full screen");
        button.Click += (_, _) => MainWindow.Instance.ShowFullScreen(element);
        panel.Children.Add(button);

        element.DoubleTapped += (_, e) =>
        {
            e.Handled = true;
            MainWindow.Instance.ShowFullScreen(element);
        };
        return panel;
    }

    /// <summary>Stops and closes the player, if there is one.</summary>
    public void Stop()
    {
        if (_playingUrl is null) return;
        var row = _rows.Find(IsPlaying);
        _playingUrl = null;
        if (row is not null) UpdateButtons(row);

        if (_playerElement is { } element)
        {
            MainWindow.Instance.LeaveFullScreen();
            element.SetMediaPlayer(null);
            _playerElement = null;
        }
        RemovePlayerPanel();
        _playerPanel = null;
        ClosePlayer();
    }

    private void ClosePlayer()
    {
        if (_player is not { } player) return;
        _player = null;
        if (player.Volume != AppSettings.Current.PlayerVolume)
        {
            AppSettings.Current.PlayerVolume = player.Volume;
            AppSettings.Current.Save();
        }
        player.Source = null;
        player.Dispose();
    }

    private void ShowPlayError(string url, MediaPlayerError error)
    {
        var row = _rows.Find(IsPlaying);
        Stop();
        if (row is null) return;

        // The files are WebM and Ogg, which Windows plays with add-ons that are normally already there.
        var text = error is MediaPlayerError.SourceNotSupported or MediaPlayerError.DecodingError
            ? "Windows couldn't play this. If that happens with every song, get the free Web Media Extensions and VP9 Video Extensions from the Microsoft Store."
            : "Couldn't load this from AnimeThemes.";
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new HyperlinkButton { Content = "Open in your browser", NavigateUri = new Uri(url) });
        _playingUrl = url; // so the row's button closes the message
        _playerPanel = panel;
        PlacePlayerPanel(row);
        UpdateButtons(row);
    }

    private void PlacePlayerPanel(Row row)
    {
        if (_playerPanel is null) return;
        var rows = row.Song.IsOpening ? OpeningRows : EndingRows;
        rows.Children.Insert(rows.Children.IndexOf(row.Element) + 1, _playerPanel);
    }

    private void RemovePlayerPanel()
    {
        if (_playerPanel?.Parent is StackPanel parent) parent.Children.Remove(_playerPanel);
    }
}
