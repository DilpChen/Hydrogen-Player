using HydrogenPlayer.Controls;
using HydrogenPlayer.Models;
using HydrogenPlayer.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HydrogenPlayer.Views;

public sealed partial class HomePage : Page
{
    private readonly MusicLibraryService _library = App.Library;
    private readonly PlaybackService _player = App.Player;
    private IReadOnlyList<Track> _favorites = Array.Empty<Track>();

    public HomePage()
    {
        InitializeComponent();
    }

    public event EventHandler? ShowLibraryRequested;
    public event EventHandler? ShowFavoritesRequested;
    public event EventHandler? ShowPlaylistsRequested;
    public event EventHandler<string>? PlaylistRequested;

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        _library.LibraryChanged += Library_LibraryChanged;
        try
        {
            await _library.InitializeAsync();
            RefreshHome();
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

    private void Library_LibraryChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(RefreshHome);

    private void Mix_Click(object sender, RoutedEventArgs e)
    {
        var tracks = _library.State.Tracks.ToArray();
        if (tracks.Length == 0) return;
        Random.Shared.Shuffle(tracks);
        _player.PlayTracks(tracks, tracks[0]);
    }

    private void RefreshHome()
    {
        var tracks = _library.State.Tracks;
        var albumCount = tracks.GroupBy(track => new { track.Album, track.Artist }).Count();
        var artistCount = tracks.Select(track => track.Artist).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        _favorites = tracks
            .Where(track => track.IsFavorite)
            .OrderByDescending(track => track.DateFavorited)
            .ThenBy(track => track.Title)
            .ToList();

        SongCountText.Text = tracks.Count.ToString();
        AlbumCountText.Text = albumCount.ToString();
        ArtistCountText.Text = artistCount.ToString();
        FavoriteCountText.Text = _favorites.Count.ToString();
        MixButton.Visibility = tracks.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        LibrarySummaryText.Visibility = tracks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        FavoriteTrackList.Tracks = _favorites.Take(5).ToList();
        FavoriteTrackList.Visibility = _favorites.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        FavoritesEmptyText.Visibility = _favorites.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var playlists = _library.State.Playlists.OrderBy(playlist => playlist.Name).ToList();
        PlaylistsList.ItemsSource = playlists;
        PlaylistsList.Visibility = playlists.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        PlaylistsEmptyText.Visibility = playlists.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void FavoriteTrackList_TrackActivated(object? sender, Track track)
    {
        if (_favorites.Count > 0)
        {
            _player.PlayTracks(_favorites, track);
        }
    }

    private void PlaylistsList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is Playlist playlist)
        {
            PlaylistRequested?.Invoke(this, playlist.Id);
        }
    }

    private void ShowLibrary_Click(object sender, RoutedEventArgs e) => ShowLibraryRequested?.Invoke(this, EventArgs.Empty);

    private void ShowFavorites_Click(object sender, RoutedEventArgs e) => ShowFavoritesRequested?.Invoke(this, EventArgs.Empty);

    private void ShowPlaylists_Click(object sender, RoutedEventArgs e) => ShowPlaylistsRequested?.Invoke(this, EventArgs.Empty);
}
