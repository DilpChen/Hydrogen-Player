using CommunityToolkit.WinUI.Controls;
using HydrogenPlayer.Helpers;
using HydrogenPlayer.Models;
using HydrogenPlayer.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using WinRT.Interop;

namespace HydrogenPlayer.Views;

public sealed partial class LibraryPage : Page
{
    private readonly MusicLibraryService _library = App.Library;
    private readonly PlaybackService _player = App.Player;
    private IReadOnlyList<Track> _visibleTracks = Array.Empty<Track>();
    private int _viewMode;
    private bool _isPageReady;
    private bool _isImportInProgress;
    private DispatcherQueueTimer? _statusTimer;

    public LibraryPage()
    {
        InitializeComponent();
        _isPageReady = true;
    }

    private void Page_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Width < 1150;
        var tight = e.NewSize.Width < 900;
        LibraryRoot.Margin = compact ? new Thickness(24, 20, 24, 16) : new Thickness(36, 24, 36, 20);
        LibraryCommandBar.DefaultLabelPosition = compact
            ? CommandBarDefaultLabelPosition.Collapsed
            : CommandBarDefaultLabelPosition.Right;
        SummaryText.Visibility = e.NewSize.Width < 1200 ? Visibility.Collapsed : Visibility.Visible;
        SortLabel.Visibility = tight ? Visibility.Collapsed : Visibility.Visible;
        SortComboBox.MinWidth = tight ? 116 : 132;
        FilterSummaryPanel.Spacing = tight ? 6 : 10;
    }

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        _library.LibraryChanged += Library_LibraryChanged;
        try
        {
            await _library.InitializeAsync();
            RefreshLibrary();
        }
        catch (CorruptLibraryException)
        {
            // MainWindow owns the backup/recovery dialog for a corrupt library.
        }
        catch (Exception exception)
        {
            ShowStatus(Loc.Format("Code_LibraryPage_LoadFailed", exception.Message), InfoBarSeverity.Error);
        }
    }

    private void Page_Unloaded(object sender, RoutedEventArgs e)
    {
        _library.LibraryChanged -= Library_LibraryChanged;
        _statusTimer?.Stop();
    }

    private void Library_LibraryChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(RefreshLibrary);

    private void RefreshLibrary() => ApplySorting();

    private void ApplySorting()
    {
        IEnumerable<Track> tracks = _library.State.Tracks;
        var sort = (SortComboBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "date";
        tracks = sort switch
        {
            "alpha" => tracks.OrderBy(track => track.Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(track => track.Artist, StringComparer.OrdinalIgnoreCase),
            "title" => tracks.OrderBy(track => track.Title, StringComparer.OrdinalIgnoreCase),
            "artist" => tracks.OrderBy(track => track.Artist, StringComparer.OrdinalIgnoreCase)
                .ThenBy(track => track.Album, StringComparer.OrdinalIgnoreCase)
                .ThenBy(track => track.Title, StringComparer.OrdinalIgnoreCase),
            "album" => tracks.OrderBy(track => track.Album, StringComparer.OrdinalIgnoreCase)
                .ThenBy(track => track.Artist, StringComparer.OrdinalIgnoreCase)
                .ThenBy(track => track.Title, StringComparer.OrdinalIgnoreCase),
            "duration" => tracks.OrderByDescending(track => track.Duration)
                .ThenBy(track => track.Title, StringComparer.OrdinalIgnoreCase),
            _ => tracks.OrderByDescending(track => track.DateAdded)
        };

        _visibleTracks = tracks.ToList();
        TrackList.Tracks = _visibleTracks;
        TrackGallery.Tracks = _visibleTracks;
        var totalTrackCount = _library.State.Tracks.Count;
        SummaryText.Text = Loc.Format("Code_Common_TrackCount", totalTrackCount);

        EmptyState.Visibility = totalTrackCount == 0 && ImportStatus.Visibility != Visibility.Visible
            ? Visibility.Visible
            : Visibility.Collapsed;
        EmptyStateTitle.Text = Loc.Get("Code_LibraryPage_EmptyStateTitle");
        EmptyStateDescription.Text = Loc.Get("Code_LibraryPage_EmptyStateDescription");
        ImportFolderButton.Visibility = totalTrackCount == 0 ? Visibility.Visible : Visibility.Collapsed;

        var artists = _visibleTracks
            .GroupBy(track => track.Artist)
            .Select(group =>
            {
                var artistTracks = group.ToList();
                var imagePath = _library.GetArtistImagePath(group.Key, artistTracks)
                    ?? MusicLibraryService.DefaultArtistImagePath;
                return new ArtistGroup(group.Key, Loc.Format("Code_Common_TrackCount", group.Count()), imagePath, artistTracks);
            })
            .OrderBy(group => group.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        ArtistsView.ItemsSource = artists;
        ArtistsGallery.ItemsSource = artists;

        var albums = _visibleTracks
            .GroupBy(track => new { track.Album, track.Artist })
            .Select(group => new AlbumGroup(
                group.Key.Album,
                group.Key.Artist,
                Loc.Format("Code_Common_TrackCount", group.Count()),
                group.FirstOrDefault(track => !string.IsNullOrWhiteSpace(track.AlbumArtPath))?.AlbumArtPath,
                group.ToList()))
            .OrderBy(group => group.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        AlbumsView.ItemsSource = albums;
        AlbumsGallery.ItemsSource = albums;

        UpdateVisibleCollection();
    }

    private void UpdateVisibleCollection()
    {
        if (TrackList is null || TrackGallery is null ||
            ArtistsView is null || ArtistsGallery is null ||
            AlbumsView is null || AlbumsGallery is null)
        {
            return;
        }

        var hasTracks = _visibleTracks.Count > 0;
        var isListMode = _viewMode == 0;
        TrackList.Visibility = LibrarySegmented.SelectedIndex == 0 && isListMode && hasTracks ? Visibility.Visible : Visibility.Collapsed;
        TrackGallery.Visibility = LibrarySegmented.SelectedIndex == 0 && !isListMode && hasTracks ? Visibility.Visible : Visibility.Collapsed;
        ArtistsView.Visibility = LibrarySegmented.SelectedIndex == 1 && isListMode && hasTracks ? Visibility.Visible : Visibility.Collapsed;
        ArtistsGallery.Visibility = LibrarySegmented.SelectedIndex == 1 && !isListMode && hasTracks ? Visibility.Visible : Visibility.Collapsed;
        AlbumsView.Visibility = LibrarySegmented.SelectedIndex == 2 && isListMode && hasTracks ? Visibility.Visible : Visibility.Collapsed;
        AlbumsGallery.Visibility = LibrarySegmented.SelectedIndex == 2 && !isListMode && hasTracks ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ViewMode_SelectionChanged(object sender, EventArgs e)
    {
        _viewMode = ViewSelector.SelectedIndex;
        UpdateVisibleCollection();
    }

    private void LibrarySegmented_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateVisibleCollection();

    private void Sort_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isPageReady)
        {
            ApplySorting();
        }
    }

    private void TrackList_TrackActivated(object? sender, Track track)
    {
        if (_visibleTracks.Count > 0)
        {
            _player.PlayTracks(_visibleTracks, track);
        }
    }

    private void ArtistsView_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ArtistGroup artistGroup)
        {
            Frame?.Navigate(typeof(ArtistPage), artistGroup.Name);
        }
    }

    private void AlbumsView_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is AlbumGroup albumGroup)
        {
            Frame?.Navigate(typeof(AlbumPage), new AlbumReference(albumGroup.Name, albumGroup.Artist));
        }
    }

    private void ArtistsView_RightTapped(object sender, RightTappedRoutedEventArgs e) => ShowArtistImageMenu(sender, e);

    private void ArtistsGallery_RightTapped(object sender, RightTappedRoutedEventArgs e) => ShowArtistImageMenu(sender, e);

    private void ShowArtistImageMenu(object sender, RightTappedRoutedEventArgs e)
    {
        if (e.OriginalSource is not FrameworkElement { DataContext: ArtistGroup artistGroup } ||
            sender is not FrameworkElement target)
        {
            return;
        }

        var flyout = new MenuFlyout();
        var changeImageItem = new MenuFlyoutItem { Text = Loc.Get("Code_LibraryPage_ChangeArtistImage") };
        changeImageItem.Click += async (_, _) => await ChangeArtistImageAsync(artistGroup.Name);
        flyout.Items.Add(changeImageItem);
        flyout.ShowAt(target, e.GetPosition(target));
    }

    private async Task ChangeArtistImageAsync(string artist)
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
                await _library.SetArtistImageAsync(artist, imagePath);
            }
        }
        catch (Exception exception)
        {
            ShowStatus(Loc.Format("Code_LibraryPage_CannotOpenImagePicker", exception.Message), InfoBarSeverity.Error);
        }
    }

    private void GalleryCard_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Border border)
        {
            SetGalleryCardHover(border, isHovered: true);
        }
    }

    private void GalleryCard_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Border border)
        {
            SetGalleryCardHover(border, isHovered: false);
        }
    }

    private static void SetGalleryCardHover(Border border, bool isHovered)
    {
        const string hoverState = "GalleryCardHovered";
        if (isHovered ? Equals(border.Tag, hoverState) : border.Tag is null)
        {
            return;
        }

        border.Tag = isHovered ? hoverState : null;
        var duration = TimeSpan.FromMilliseconds(Motion.Enabled ? (isHovered ? 125 : 155) : 0);
        var easingMode = EasingMode.EaseOut;

        var storyboard = new Storyboard();
        var scale = isHovered && Motion.Enabled ? 1.018 : 1.0;
        foreach (var property in new[]
                 {
                     "(UIElement.RenderTransform).(CompositeTransform.ScaleX)",
                     "(UIElement.RenderTransform).(CompositeTransform.ScaleY)"
                 })
        {
            var animation = new DoubleAnimation
            {
                To = scale,
                Duration = duration,
                EasingFunction = new CubicEase { EasingMode = easingMode }
            };
            Storyboard.SetTarget(animation, border);
            Storyboard.SetTargetProperty(animation, property);
            storyboard.Children.Add(animation);
        }

        var overlay = border.Child is Grid root
            ? root.Children.OfType<Border>().FirstOrDefault(child => Equals(child.Tag, "GalleryCardHoverOverlay"))
            : null;
        if (overlay is not null)
        {
            var animation = new DoubleAnimation
            {
                To = isHovered ? 1.0 : 0.0,
                Duration = duration,
                EasingFunction = new CubicEase { EasingMode = easingMode }
            };
            Storyboard.SetTarget(animation, overlay);
            Storyboard.SetTargetProperty(animation, "Opacity");
            storyboard.Children.Add(animation);
        }

        storyboard.Begin();
    }

    private async void AddFiles_Click(object sender, RoutedEventArgs e)
    {
        if (_isImportInProgress)
        {
            ShowStatus(Loc.Get("Code_LibraryPage_ImportAlreadyRunning"), InfoBarSeverity.Informational);
            return;
        }

        try
        {
            var files = FileDialogService.PickFiles(
                WindowNative.GetWindowHandle(App.MainWindow),
                Loc.Get("Code_LibraryPage_ChooseMusicFiles"),
                Loc.Get("Code_LibraryPage_AudioFiles"),
                "*.mp3;*.m4a;*.aac;*.wav;*.flac;*.ogg;*.oga;*.opus;*.wma;*.aiff;*.aif",
                allowMultiple: true);
            if (files.Length > 0)
            {
                await ImportAsync(files);
            }
        }
        catch (Exception exception)
        {
            ShowStatus(Loc.Format("Code_LibraryPage_CannotOpenFilePicker", exception.Message), InfoBarSeverity.Error);
        }
    }

    private async void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_isImportInProgress)
        {
            ShowStatus(Loc.Get("Code_LibraryPage_ImportAlreadyRunning"), InfoBarSeverity.Informational);
            return;
        }

        try
        {
            var folder = await FileDialogService.PickFolderAsync(
                WindowNative.GetWindowHandle(App.MainWindow),
                Loc.Get("Code_Common_ChooseMusicFolder"));
            if (folder is null)
            {
                return;
            }

            _isImportInProgress = true;
            ImportStatus.Visibility = Visibility.Visible;
            ImportStatusText.Text = Loc.Get("Code_LibraryPage_AddingAndScanningFolder");
            EmptyState.Visibility = Visibility.Collapsed;
            // AddFolderAsync also registers the folder for future automatic
            // scans. ImportPathsAsync alone only adds its current files.
            await _library.AddFolderAsync(folder);
            var errorCount = _library.LastImportErrors.Count;
            ShowStatus(
                errorCount > 0 ? Loc.Format("Code_Import_ImportedWithFailures", errorCount) : Loc.Get("Code_LibraryPage_FolderAdded"),
                errorCount > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success);
        }
        catch (Exception exception)
        {
            ShowStatus(Loc.Format("Code_LibraryPage_CannotAddFolder", exception.Message), InfoBarSeverity.Error);
        }
        finally
        {
            if (_isImportInProgress)
            {
                _isImportInProgress = false;
                ImportStatus.Visibility = Visibility.Collapsed;
                RefreshLibrary();
            }
        }
    }

    private async Task ImportAsync(IEnumerable<string> paths)
    {
        if (_isImportInProgress)
        {
            return;
        }

        _isImportInProgress = true;
        ImportStatus.Visibility = Visibility.Visible;
        ImportStatusText.Text = Loc.Get("Code_LibraryPage_ScanningMetadata");
        EmptyState.Visibility = Visibility.Collapsed;
        var progress = new Progress<ImportProgress>(update =>
        {
            ImportStatusText.Text = update.Total == 0
                ? Loc.Get("Code_LibraryPage_ScanningFolder")
                : Loc.Format("Code_LibraryPage_ImportingProgress", Math.Min(update.Processed + 1, update.Total), update.Total, update.CurrentFile);
        });

        try
        {
            var imported = await _library.ImportPathsAsync(paths, progress);
            var errorCount = _library.LastImportErrors.Count;
            var message = errorCount > 0
                ? imported.Count > 0
                    ? Loc.Format("Code_LibraryPage_ImportedWithFailures", imported.Count, errorCount)
                    : Loc.Format("Code_LibraryPage_NoSongsImportedWithFailures", errorCount)
                : imported.Count > 0 ? Loc.Format("Code_LibraryPage_LocalSongsAdded", imported.Count) : Loc.Get("Code_LibraryPage_NoNewAudioFiles");
            ShowStatus(message, errorCount > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ShowStatus(Loc.Format("Code_Import_ImportFailed", ex.Message), InfoBarSeverity.Error);
        }
        finally
        {
            _isImportInProgress = false;
            ImportStatus.Visibility = Visibility.Collapsed;
            RefreshLibrary();
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Control button || _isImportInProgress) return;
        _isImportInProgress = true;
        button.IsEnabled = false;
        ImportStatus.Visibility = Visibility.Visible;
        ImportStatusText.Text = Loc.Get("Code_SettingsPage_ScanningManagedFolders");
        EmptyState.Visibility = Visibility.Collapsed;
        try
        {
            // Refresh rescans managed folders (which also refreshes artwork
            // and retries uncached covers) instead of only refreshing caches.
            var skippedFolders = await _library.ScanManagedFoldersAsync();
            var errorCount = _library.LastImportErrors.Count;
            RefreshLibrary();
            if (errorCount > 0)
            {
                ShowStatus(Loc.Format("Code_SettingsPage_ScanCompleteWithFailures", errorCount), InfoBarSeverity.Warning);
            }
            else if (skippedFolders > 0)
            {
                ShowStatus(Loc.Format("Code_SettingsPage_ScanCompleteSkippedFolders", skippedFolders), InfoBarSeverity.Warning);
            }
            else
            {
                ShowStatus(Loc.Get("Code_LibraryPage_LibraryRefreshed"), InfoBarSeverity.Informational);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { ShowStatus(Loc.Format("Code_Import_ScanFailed", ex.Message), InfoBarSeverity.Error); }
        finally
        {
            _isImportInProgress = false;
            ImportStatus.Visibility = Visibility.Collapsed;
            button.IsEnabled = true;
            RefreshLibrary();
        }
    }

    private void ShowStatus(string message, InfoBarSeverity severity)
    {
        StatusBar.Message = message;
        StatusBar.Severity = severity;
        StatusBar.IsOpen = true;
        _statusTimer?.Stop();
        _statusTimer ??= DispatcherQueue.CreateTimer();
        _statusTimer.Interval = TimeSpan.FromSeconds(3);
        _statusTimer.Tick -= StatusTimer_Tick;
        _statusTimer.Tick += StatusTimer_Tick;
        _statusTimer.Start();
    }

    private void StatusTimer_Tick(object? sender, object e)
    {
        StatusBar.IsOpen = false;
        _statusTimer?.Stop();
    }

    private sealed record ArtistGroup(
        string Name,
        string CountText,
        string? ImagePath,
        IReadOnlyList<Track> Tracks);

    private sealed record AlbumGroup(
        string Name,
        string Artist,
        string CountText,
        string? AlbumArtPath,
        IReadOnlyList<Track> Tracks);
}
