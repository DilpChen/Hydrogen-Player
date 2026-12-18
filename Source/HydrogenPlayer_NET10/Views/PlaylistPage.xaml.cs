namespace HydrogenPlayer.Views
{
    using HydrogenPlayer.Controls;
    using HydrogenPlayer.Helpers;
    using HydrogenPlayer.Models;
    using HydrogenPlayer.Services;
    using Microsoft.UI.Xaml;
    using Microsoft.UI.Xaml.Controls;
    using Microsoft.UI.Xaml.Input;
    using Microsoft.UI.Xaml.Navigation;

    public sealed partial class PlaylistPage : Page
    {
        private readonly MusicLibraryService _library = App.Library;
        private readonly PlaybackService _player = App.Player;
        private Playlist _playlist = null!;

        public PlaylistPage()
        {
            InitializeComponent();
            AddTracksDialog.IsPrimaryButtonEnabled = false;
            AddTracksList.SelectionChanged += (_, _) =>
                AddTracksDialog.IsPrimaryButtonEnabled = AddTracksList.SelectedItems.Count > 0;
            AddTracksDialog.PrimaryButtonClick += AddTracksDialog_PrimaryButtonClick;
        }

        public event EventHandler? BackRequested;
        public event EventHandler? PlaylistDeleted;

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            var playlist = _library.State.Playlists.FirstOrDefault(item => item.Id == e.Parameter as string);
            if (playlist is null)
            {
                Frame?.Navigate(typeof(PlaylistsPage));
                return;
            }

            _playlist = playlist;
            TrackList.PlaylistId = playlist.Id;
        }

        private async void Page_Loaded(object sender, RoutedEventArgs e)
        {
            _library.LibraryChanged += Library_LibraryChanged;
            try
            {
                await _library.InitializeAsync();
                RefreshPlaylist();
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

        private void Library_LibraryChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(RefreshPlaylist);

        private void RefreshPlaylist()
        {
            if (_playlist is null)
            {
                return;
            }

            PlaylistTitle.Text = _playlist.Name;
            PlaylistSummary.Text = _playlist.TrackCountText;
            PlayAllButton.IsEnabled = _playlist.Tracks.Count > 0;
            TrackList.Tracks = _playlist.Tracks.ToList();
            EmptyState.Visibility = _playlist.Tracks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            TrackList.Visibility = _playlist.Tracks.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private void PlayAll_Click(object sender, RoutedEventArgs e)
        {
            if (_playlist.Tracks.Count > 0)
            {
                _player.PlayTracks(_playlist.Tracks.ToList(), _playlist.Tracks[0]);
            }
        }

        private void TrackList_TrackActivated(object? sender, Track track) => _player.PlayTracks(_playlist.Tracks.ToList(), track);

        private async void AddTracks_Click(object sender, RoutedEventArgs e)
        {
            AddTracksList.SelectedItems.Clear();
            var existingIds = _playlist.Tracks.Select(track => track.Id).ToHashSet();
            var existingPaths = _playlist.Tracks.Select(track => Path.GetFullPath(track.FilePath)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            AddTracksList.ItemsSource = _library.State.Tracks
                .Where(track => !existingIds.Contains(track.Id) && !existingPaths.Contains(Path.GetFullPath(track.FilePath)))
                .OrderBy(track => track.Title)
                .ToList();
            AddTracksDialog.RequestedTheme = ActualTheme;
            await AddTracksDialog.ShowAsync();
        }

        private void AddTracksDialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
        {
            if (AddTracksList.SelectedItems.Count == 0) { args.Cancel = true; return; }
            _library.AddToPlaylist(_playlist.Id, AddTracksList.SelectedItems.OfType<Track>());
        }

        private async void Rename_Click(object sender, RoutedEventArgs e)
        {
            var nameBox = new TextBox { Text = _playlist.Name };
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
                _library.RenamePlaylist(_playlist.Id, nameBox.Text);
            }
        }

        private async void Delete_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new ContentDialog
            {
                Title = Loc.Get("Code_PlaylistPage_DeletePlaylistTitle"),
                Content = Loc.Format("Code_PlaylistPage_DeletePlaylistContent", _playlist.Name),
            PrimaryButtonText = Loc.Get("Code_Common_Delete"),
            CloseButtonText = Loc.Get("Code_Common_Cancel"),
            XamlRoot = this.XamlRoot,
            RequestedTheme = ActualTheme
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                _library.DeletePlaylist(_playlist.Id);
                PlaylistDeleted?.Invoke(this, EventArgs.Empty);
            }
        }

        private void Back_Click(object sender, RoutedEventArgs e) => BackRequested?.Invoke(this, EventArgs.Empty);
    }
}

