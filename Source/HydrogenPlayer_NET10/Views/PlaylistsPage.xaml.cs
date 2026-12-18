using HydrogenPlayer.Helpers;
using HydrogenPlayer.Models;
using HydrogenPlayer.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using WinRT.Interop;

namespace HydrogenPlayer.Views;

public sealed partial class PlaylistsPage : Page
{
    private readonly MusicLibraryService _library = App.Library;
    private int _viewMode;
    private bool _isPageReady;
    private IReadOnlyList<Playlist> _visiblePlaylists = Array.Empty<Playlist>();

    public PlaylistsPage()
    {
        InitializeComponent();
        _isPageReady = true;
    }

    public event EventHandler<Playlist>? PlaylistOpened;

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        _library.LibraryChanged += Library_LibraryChanged;
        try
        {
            await _library.InitializeAsync();
            RefreshPlaylists();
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

    private void Library_LibraryChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(RefreshPlaylists);

    private void RefreshPlaylists()
    {
        if (!_isPageReady)
        {
            return;
        }

        var query = SearchBox.Text.Trim();
        _visiblePlaylists = _library.State.Playlists
            .Where(playlist => string.IsNullOrWhiteSpace(query) || playlist.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(playlist => playlist.DateCreated)
            .ToList();
        PlaylistsView.ItemsSource = _visiblePlaylists;
        PlaylistsGallery.ItemsSource = _visiblePlaylists;
        var hasPlaylists = _visiblePlaylists.Count > 0;
        ViewSelector.Visibility = _library.State.Playlists.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyState.Visibility = hasPlaylists ? Visibility.Collapsed : Visibility.Visible;
        PlaylistsView.Visibility = hasPlaylists && _viewMode == 0 ? Visibility.Visible : Visibility.Collapsed;
        PlaylistsGallery.Visibility = hasPlaylists && _viewMode > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshPlaylists();

    private void ViewMode_SelectionChanged(object sender, EventArgs e)
    {
        _viewMode = ViewSelector.SelectedIndex;
        RefreshPlaylists();
    }

    private void PlaylistsGallery_PlaylistActivated(object? sender, Playlist playlist)
    {
        PlaylistOpened?.Invoke(this, playlist);
    }

    private async void NewPlaylist_Click(object sender, RoutedEventArgs e)
    {
        await NewPlaylistCoreAsync();
    }

    private async Task NewPlaylistCoreAsync()
    {
        var nameBox = new TextBox { PlaceholderText = Loc.Get("Code_PlaylistsPage_PlaylistNamePlaceholder") };
        var dialog = new ContentDialog
        {
            Title = Loc.Get("Code_PlaylistsPage_NewPlaylistTitle"),
            Content = nameBox,
            PrimaryButtonText = Loc.Get("Code_PlaylistsPage_Create"),
            CloseButtonText = Loc.Get("Code_Common_Cancel"),
            XamlRoot = this.XamlRoot,
            RequestedTheme = ActualTheme
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(nameBox.Text))
        {
            _library.CreatePlaylist(nameBox.Text);
            RefreshPlaylists();
        }
    }

    private async Task RenamePlaylistAsync(Playlist playlist)
    {
        var nameBox = new TextBox { Text = playlist.Name };
        var dialog = new ContentDialog
        {
            Title = Loc.Get("Code_PlaylistPage_RenamePlaylistTitle"),
            Content = nameBox,
            PrimaryButtonText = Loc.Get("Code_Common_Save"),
            CloseButtonText = Loc.Get("Code_Common_Cancel"),
            XamlRoot = this.XamlRoot,
            RequestedTheme = ActualTheme
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(nameBox.Text))
        {
            _library.RenamePlaylist(playlist.Id, nameBox.Text);
        }
    }

    private async void DeletePlaylist_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: Playlist playlist })
        {
            return;
        }

        var dialog = new ContentDialog
        {
            Title = Loc.Get("Code_PlaylistPage_DeletePlaylistTitle"),
            Content = Loc.Format("Code_PlaylistPage_DeletePlaylistContent", playlist.Name),
            PrimaryButtonText = Loc.Get("Code_Common_Delete"),
            CloseButtonText = Loc.Get("Code_Common_Cancel"),
            XamlRoot = this.XamlRoot,
            RequestedTheme = ActualTheme
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            _library.DeletePlaylist(playlist.Id);
        }
    }

    private void PlaylistsView_RightTapped(object sender, RightTappedRoutedEventArgs e) => ShowCoverMenu(sender, e);

    private void PlaylistsGallery_RightTapped(object sender, RightTappedRoutedEventArgs e) => ShowCoverMenu(sender, e);

    private void ShowCoverMenu(object sender, RightTappedRoutedEventArgs e)
    {
        if (e.OriginalSource is not FrameworkElement { DataContext: Playlist playlist } ||
            sender is not FrameworkElement target)
        {
            return;
        }

        var flyout = new MenuFlyout();
        var renameItem = new MenuFlyoutItem { Text = Loc.Get("Code_Common_Rename") };
        renameItem.Click += async (_, _) => await RenamePlaylistAsync(playlist);
        flyout.Items.Add(renameItem);
        var changeCoverItem = new MenuFlyoutItem { Text = Loc.Get("Code_PlaylistsPage_ChangeCover") };
        changeCoverItem.Click += async (_, _) => await ChangePlaylistCoverAsync(playlist);
        flyout.Items.Add(changeCoverItem);
        flyout.ShowAt(target, e.GetPosition(target));
    }

    private async Task ChangePlaylistCoverAsync(Playlist playlist)
    {
        try
        {
            var coverPath = FileDialogService.PickFile(
                WindowNative.GetWindowHandle(App.MainWindow),
                Loc.Get("Code_PlaylistsPage_ChoosePlaylistCover"),
                Loc.Get("Code_Common_ImageFiles"),
                "*.jpg;*.jpeg;*.png;*.bmp;*.webp");
            if (coverPath is null)
            {
                return;
            }

            var extension = Path.GetExtension(coverPath).ToLowerInvariant();
            var supportedExtension = extension is ".jpg" or ".jpeg" or ".png" or ".bmp" or ".webp";
            if (!supportedExtension || !await AlbumArtCache.IsSquareImageAsync(coverPath, CancellationToken.None))
            {
                var dialog = new ContentDialog
                {
                    XamlRoot = this.XamlRoot,
                    RequestedTheme = ActualTheme,
                    Title = Loc.Get("Code_PlaylistsPage_UnsupportedImageTitle"),
                    Content = Loc.Get("Code_PlaylistsPage_UnsupportedImageContent"),
                    CloseButtonText = Loc.Get("Code_Common_OK")
                };
                await dialog.ShowAsync();
                return;
            }

            await _library.SetPlaylistCoverAsync(playlist, coverPath);
        }
        catch (Exception exception)
        {
            var dialog = new ContentDialog
            {
                XamlRoot = this.XamlRoot,
                RequestedTheme = ActualTheme,
                Title = Loc.Get("Code_PlaylistsPage_CannotChangeCover"),
                Content = exception.Message,
                CloseButtonText = Loc.Get("Code_Common_OK")
            };
            await dialog.ShowAsync();
        }
    }

    private void PlaylistsView_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is Playlist playlist)
        {
            PlaylistOpened?.Invoke(this, playlist);
        }
    }
}
