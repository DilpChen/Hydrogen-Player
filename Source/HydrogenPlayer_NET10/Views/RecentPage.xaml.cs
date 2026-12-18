using HydrogenPlayer.Controls;
using HydrogenPlayer.Models;
using HydrogenPlayer.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HydrogenPlayer.Views;

public sealed partial class RecentPage : Page
{
    private readonly MusicLibraryService _library = App.Library;
    private readonly PlaybackService _player = App.Player;
    private IReadOnlyList<Track> _recentTracks = Array.Empty<Track>();
    private IReadOnlyList<Track> _visibleRecentTracks = Array.Empty<Track>();
    private bool _isPageReady;

    public RecentPage()
    {
        InitializeComponent();
        _isPageReady = true;
    }

    public event EventHandler? ShowLibraryRequested;

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        _library.LibraryChanged += Library_LibraryChanged;
        _library.RecentChanged += Library_RecentChanged;
        try
        {
            await _library.InitializeAsync();
            RefreshRecent();
        }
        catch (CorruptLibraryException)
        {
            // MainWindow owns the backup/recovery dialog.
        }
    }

    private void Page_Unloaded(object sender, RoutedEventArgs e)
    {
        _library.LibraryChanged -= Library_LibraryChanged;
        _library.RecentChanged -= Library_RecentChanged;
    }

    private void Library_LibraryChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(RefreshRecent);

    private void Library_RecentChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(RefreshRecent);

    private void RefreshRecent()
    {
        if (!_isPageReady)
        {
            return;
        }

        _recentTracks = _library.GetRecentTracks();
        _visibleRecentTracks = _recentTracks;
        RecentTrackList.Tracks = _visibleRecentTracks;
        var hasTracks = _visibleRecentTracks.Count > 0;
        EmptyState.Visibility = hasTracks ? Visibility.Collapsed : Visibility.Visible;
        RecentTrackList.Visibility = hasTracks ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RecentTrackList_TrackActivated(object? sender, Track track)
    {
        if (_visibleRecentTracks.Count > 0)
        {
            _player.PlayTracks(_visibleRecentTracks, track);
        }
    }

    private void ShowLibrary_Click(object sender, RoutedEventArgs e) => ShowLibraryRequested?.Invoke(this, EventArgs.Empty);
}
