using HydrogenPlayer.Helpers;
using HydrogenPlayer.Controls;
using HydrogenPlayer.Models;
using HydrogenPlayer.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HydrogenPlayer.Views;

public sealed partial class FavoritesPage : Page
{
    private readonly MusicLibraryService _library = App.Library;
    private readonly PlaybackService _player = App.Player;
    private IReadOnlyList<Track> _favorites = Array.Empty<Track>();
    private IReadOnlyList<Track> _visibleFavorites = Array.Empty<Track>();
    private int _viewMode;
    private bool _isPageReady;

    public FavoritesPage()
    {
        InitializeComponent();
        _isPageReady = true;
    }

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        _library.LibraryChanged += Library_LibraryChanged;
        try
        {
            await _library.InitializeAsync();
            RefreshFavorites();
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

    private void Library_LibraryChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(RefreshFavorites);

    private void RefreshFavorites()
    {
        if (!_isPageReady)
        {
            return;
        }

        _favorites = _library.State.Tracks
            .Where(track => track.IsFavorite)
            .OrderByDescending(track => track.DateFavorited)
            .ThenBy(track => track.Title)
            .ToList();
        var filter = (FilterComboBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "all";
        _visibleFavorites = filter switch
        {
            "lyrics" => _favorites.Where(track => App.Lyrics.FindLyricsPath(track) is not null).ToList(),
            "nolyrics" => _favorites.Where(track => App.Lyrics.FindLyricsPath(track) is null).ToList(),
            _ => _favorites
        };

        TrackList.Tracks = _visibleFavorites;
        TrackGallery.Tracks = _visibleFavorites;
        SummaryText.Text = Loc.Format("Code_FavoritesPage_Summary", _visibleFavorites.Count, _favorites.Count);
        ViewSelector.Visibility = _library.State.Tracks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var hasTracks = _visibleFavorites.Count > 0;
        PlayAllButton.IsEnabled = hasTracks;
        ShuffleButton.IsEnabled = hasTracks;
        EmptyState.Visibility = hasTracks ? Visibility.Collapsed : Visibility.Visible;
        TrackList.Visibility = hasTracks && _viewMode == 0 ? Visibility.Visible : Visibility.Collapsed;
        TrackGallery.Visibility = hasTracks && _viewMode > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Filter_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshFavorites();

    private void ViewMode_SelectionChanged(object sender, EventArgs e)
    {
        _viewMode = ViewSelector.SelectedIndex;
        RefreshFavorites();
    }

    private void TrackList_TrackActivated(object? sender, Track track)
    {
        if (_visibleFavorites.Count > 0)
        {
            _player.PlayTracks(_visibleFavorites, track);
        }
    }

    private void PlayAll_Click(object sender, RoutedEventArgs e)
    {
        if (_visibleFavorites.Count > 0)
        {
            _player.PlayTracks(_visibleFavorites, _visibleFavorites[0]);
        }
    }

    private void Shuffle_Click(object sender, RoutedEventArgs e)
    {
        if (_visibleFavorites.Count > 0)
        {
            _player.PlayShuffled(_visibleFavorites);
        }
    }
}
