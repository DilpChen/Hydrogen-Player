using HydrogenPlayer.Controls;
using HydrogenPlayer.Helpers;
using HydrogenPlayer.Models;
using HydrogenPlayer.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using WinRT.Interop;

namespace HydrogenPlayer.Views;

public sealed partial class ArtistPage : Page
{
    private readonly MusicLibraryService _library = App.Library;
    private readonly PlaybackService _player = App.Player;
    private string _artistName = string.Empty;
    private IReadOnlyList<Track> _tracks = Array.Empty<Track>();
    private string? _currentArtistImagePath;
    private bool _isPageReady;

    public ArtistPage()
    {
        InitializeComponent();
        _isPageReady = true;
    }

    public event EventHandler? BackRequested;
    public event EventHandler<AlbumReference>? AlbumRequested;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _artistName = e.Parameter as string ?? string.Empty;
        if (string.IsNullOrWhiteSpace(_artistName))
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
            RefreshArtist();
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

    private void Library_LibraryChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(RefreshArtist);

    private void RefreshArtist()
    {
        _tracks = _library.State.Tracks
            .Where(track => track.Artist.Equals(_artistName, StringComparison.OrdinalIgnoreCase))
            .OrderBy(track => track.Album, StringComparer.OrdinalIgnoreCase)
            .ThenBy(track => track.Duration)
            .ToList();
        var albums = _tracks
            .GroupBy(track => track.Album)
            .Select(group => new ArtistAlbumGroup(
                group.Key,
                Loc.Format("Code_Common_TrackCount", group.Count()),
                group.FirstOrDefault(track => !string.IsNullOrWhiteSpace(track.AlbumArtPath))?.AlbumArtPath))
            .OrderBy(album => album.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        ArtistNameText.Text = _artistName;
        SongCountText.Text = Loc.Format("Code_Common_TrackCount", _tracks.Count);
        AlbumCountText.Text = Loc.Format("Code_Common_AlbumCount", albums.Count);
        TrackList.Tracks = _tracks;
        AlbumsGrid.ItemsSource = albums;
        UpdateArtistImage();
        UpdateTabVisibility();
    }

    private void UpdateArtistImage()
    {
        var displayPath = _library.GetArtistImagePath(_artistName, _tracks)
            ?? MusicLibraryService.DefaultArtistImagePath;
        if (string.Equals(_currentArtistImagePath, displayPath, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _currentArtistImagePath = displayPath;
        ArtistImage.Source = null;
        if (!string.IsNullOrWhiteSpace(displayPath))
        {
            ArtistImage.Source = new BitmapImage(new Uri(displayPath, UriKind.Absolute))
            {
                DecodePixelWidth = 320,
                DecodePixelHeight = 320
            };
        }
    }

    private void UpdateTabVisibility()
    {
        if (!_isPageReady || TrackList is null || AlbumsGrid is null)
        {
            return;
        }

        var showAlbums = ArtistTabs.SelectedIndex == 1;
        TrackList.Visibility = showAlbums ? Visibility.Collapsed : Visibility.Visible;
        AlbumsGrid.Visibility = showAlbums ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ArtistTabs_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateTabVisibility();

    private void PlayAll_Click(object sender, RoutedEventArgs e)
    {
        if (_tracks.Count > 0)
        {
            _player.PlayTracks(_tracks, _tracks[0]);
        }
    }

    private void TrackList_TrackActivated(object? sender, Track track) => _player.PlayTracks(_tracks, track);

    private void AlbumsGrid_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ArtistAlbumGroup album)
        {
            AlbumRequested?.Invoke(this, new AlbumReference(album.Name, _artistName));
        }
    }

    private async void ChangeArtistImage_Click(object sender, RoutedEventArgs e) => await ChangeArtistImageAsync();

    private async Task ChangeArtistImageAsync()
    {
        try
        {
            var imagePath = FileDialogService.PickFile(
                WindowNative.GetWindowHandle(App.MainWindow),
                Loc.Get("Code_Common_ChooseArtistImage"),
                Loc.Get("Code_Common_ImageFiles"),
                "*.jpg;*.jpeg;*.png;*.bmp;*.webp");
            if (imagePath is not null)
            {
                await _library.SetArtistImageAsync(_artistName, imagePath);
                UpdateArtistImage();
            }
        }
        catch (Exception exception)
        {
            var dialog = new ContentDialog
            {
                RequestedTheme = ActualTheme,
                XamlRoot = XamlRoot,
                Title = Loc.Get("Code_ArtistPage_CannotChangeArtistImage"),
                Content = exception.Message,
                CloseButtonText = Loc.Get("Code_Common_OK")
            };
            await dialog.ShowAsync();
        }
    }

    private void BackButton_PointerMoved(object sender, PointerRoutedEventArgs e) => BackButtonHover.Opacity = 0.08;

    private void BackButton_PointerExited(object sender, PointerRoutedEventArgs e) => BackButtonHover.Opacity = 0;

    private void BackButton_PointerPressed(object sender, PointerRoutedEventArgs e) => BackButtonHover.Opacity = 0.14;

    private void BackButton_PointerReleased(object sender, PointerRoutedEventArgs e) => BackButtonHover.Opacity = 0.08;

    private void Back_Click(object sender, RoutedEventArgs e) => BackRequested?.Invoke(this, EventArgs.Empty);

    private sealed record ArtistAlbumGroup(string Name, string TrackCountText, string? CoverPath);
}
