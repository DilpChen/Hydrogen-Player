using HydrogenPlayer.Controls;
using HydrogenPlayer.Helpers;
using HydrogenPlayer.Models;
using HydrogenPlayer.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;

namespace HydrogenPlayer.Views;

public sealed partial class AlbumPage : Page
{
    private readonly MusicLibraryService _library = App.Library;
    private readonly PlaybackService _player = App.Player;
    private AlbumReference? _album;
    private IReadOnlyList<Track> _tracks = Array.Empty<Track>();
    private string? _currentCoverPath;

    public AlbumPage()
    {
        InitializeComponent();
    }

    public event EventHandler? BackRequested;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _album = e.Parameter as AlbumReference;
        if (_album is null)
        {
            Frame?.Navigate(typeof(LibraryPage));
        }
    }

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        _library.LibraryChanged += Library_LibraryChanged;
        try
        {
            await _library.InitializeAsync();
            RefreshAlbum();
        }
        catch (CorruptLibraryException)
        {
            // MainWindow owns the backup/recovery dialog.
        }
    }

    private void Page_Unloaded(object sender, RoutedEventArgs e)
    {
        _library.LibraryChanged -= Library_LibraryChanged;
    }

    private void Library_LibraryChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(RefreshAlbum);

    private void RefreshAlbum()
    {
        if (_album is null)
        {
            return;
        }

        _tracks = _library.State.Tracks
            .Where(track => track.Album.Equals(_album.Name, StringComparison.OrdinalIgnoreCase) &&
                            track.Artist.Equals(_album.Artist, StringComparison.OrdinalIgnoreCase))
            .OrderBy(track => track.Duration)
            .ToList();
        AlbumNameText.Text = _album.Name;
        AlbumArtistText.Text = _album.Artist;
        TrackCountText.Text = Loc.Format("Code_Common_TrackCount", _tracks.Count);
        var totalDuration = TimeSpan.FromTicks(_tracks.Sum(track => track.Duration.Ticks));
        DurationText.Text = totalDuration > TimeSpan.Zero ? totalDuration.ToString(@"h\:mm\:ss") : "0:00";
        TrackList.Tracks = _tracks;
        var coverPath = _tracks.FirstOrDefault(track => !string.IsNullOrWhiteSpace(track.AlbumArtPath))?.AlbumArtPath;
        var displayPath = !string.IsNullOrWhiteSpace(coverPath) &&
                          AlbumArtCache.TryGetDisplayPath(coverPath, _library.DataDirectory, out var cachedPath)
            ? cachedPath
            : null;
        if (string.Equals(_currentCoverPath, displayPath, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _currentCoverPath = displayPath;
        AlbumImage.Source = null;
        if (!string.IsNullOrWhiteSpace(displayPath))
        {
            AlbumImage.Source = new BitmapImage(new Uri(displayPath, UriKind.Absolute))
            {
                DecodePixelWidth = 360,
                DecodePixelHeight = 360
            };
        }
    }

    private void PlayAll_Click(object sender, RoutedEventArgs e)
    {
        if (_tracks.Count > 0)
        {
            _player.PlayTracks(_tracks, _tracks[0]);
        }
    }

    private void TrackList_TrackActivated(object? sender, Track track) => _player.PlayTracks(_tracks, track);

    private void BackButton_PointerMoved(object sender, PointerRoutedEventArgs e) => BackButtonHover.Opacity = 0.08;

    private void BackButton_PointerExited(object sender, PointerRoutedEventArgs e) => BackButtonHover.Opacity = 0;

    private void BackButton_PointerPressed(object sender, PointerRoutedEventArgs e) => BackButtonHover.Opacity = 0.14;

    private void BackButton_PointerReleased(object sender, PointerRoutedEventArgs e) => BackButtonHover.Opacity = 0.08;

    private void Back_Click(object sender, RoutedEventArgs e) => BackRequested?.Invoke(this, EventArgs.Empty);
}
