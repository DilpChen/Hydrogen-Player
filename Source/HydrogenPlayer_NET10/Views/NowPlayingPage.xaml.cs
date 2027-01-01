using System.Collections.ObjectModel;
using System.ComponentModel;
using HydrogenPlayer.Helpers;
using HydrogenPlayer.Models;
using HydrogenPlayer.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using WinRT.Interop;

namespace HydrogenPlayer.Views;

public sealed partial class NowPlayingPage : Page
{
    private readonly MusicLibraryService _library = App.Library;
    private readonly PlaybackService _player = App.Player;
    private readonly LyricsService _lyrics = App.Lyrics;
    private string? _currentLyricsPath;
    private string? _currentAlbumArtPath;
    private string? _currentLyricTrackId;
    private IReadOnlyList<LyricLine> _timedLyricLines = Array.Empty<LyricLine>();
    private int _currentLineIndex = -1;
    private LyricBackground? _currentBackgroundMode;
    private DispatcherQueueTimer? _lyricTimer;
    private TimeSpan _lyricPositionAnchor;
    private DateTimeOffset _lyricPositionTime = DateTimeOffset.UtcNow;
    private int _lyricScrollVersion;
    private Storyboard? _currentLineStoryboard;

    public NowPlayingPage()
    {
        InitializeComponent();
    }

    public ObservableCollection<LyricDisplayLine> LyricLines { get; } = new();

    public event EventHandler? ShowLibraryRequested;

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        _player.PropertyChanged += Player_PropertyChanged;
        _library.LibraryChanged += Library_LibraryChanged;
        _lyricTimer ??= DispatcherQueue.CreateTimer();
        _lyricTimer.Interval = TimeSpan.FromMilliseconds(50);
        _lyricTimer.Tick -= LyricTimer_Tick;
        _lyricTimer.Tick += LyricTimer_Tick;
        if (App.MainWindow is MainWindow mainWindow)
        {
            mainWindow.FullscreenChanged += MainWindow_FullscreenChanged;
        }

        UpdateFullscreenButton();
        Refresh();
    }

    private void Page_Unloaded(object sender, RoutedEventArgs e)
    {
        _currentBackgroundMode = null;
        _currentLineStoryboard?.Stop();
        _currentLineStoryboard = null;
        StopGlow();
        if (_lyricTimer is not null)
        {
            _lyricTimer.Stop();
            _lyricTimer.Tick -= LyricTimer_Tick;
        }

        _player.PropertyChanged -= Player_PropertyChanged;
        _library.LibraryChanged -= Library_LibraryChanged;
        if (App.MainWindow is MainWindow mainWindow)
        {
            mainWindow.FullscreenChanged -= MainWindow_FullscreenChanged;
            if (mainWindow.IsFullscreen)
            {
                mainWindow.ExitFullscreen();
            }
        }
    }

    private void Library_LibraryChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(() =>
    {
        if (IsLoaded) Refresh();
    });

    private void Player_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!IsLoaded) return;
        if (e.PropertyName is nameof(PlaybackService.CurrentTrack) or nameof(PlaybackService.IsPlaying))
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (IsLoaded) Refresh();
            });
        }
        else if (e.PropertyName is nameof(PlaybackService.CurrentQueue) or nameof(PlaybackService.CanGoNext))
        {
            UpdatePlaybackControls();
            if (e.PropertyName == nameof(PlaybackService.CurrentQueue) && QueueList.ItemsSource != null)
                QueueList.ItemsSource = _player.CurrentQueue.ToList();
        }
        else if (e.PropertyName == nameof(PlaybackService.Position))
        {
            _lyricPositionAnchor = _player.Position;
            _lyricPositionTime = DateTimeOffset.UtcNow;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (IsLoaded) UpdateCurrentLyricLine(_player.Position);
            });
        }
    }

    private void MainWindow_FullscreenChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(() =>
    {
        if (IsLoaded) UpdateFullscreenButton();
    });

    private void Refresh()
    {
        if (!IsLoaded) return;
        ApplyAccentVisuals();
        var track = _player.CurrentTrack;
        var hasTrack = track is not null;
        _lyricPositionAnchor = _player.Position;
        _lyricPositionTime = DateTimeOffset.UtcNow;
        UpdatePlaybackControls();
        EmptyState.Visibility = hasTrack ? Visibility.Collapsed : Visibility.Visible;
        NowPlayingPanel.Visibility = hasTrack ? Visibility.Visible : Visibility.Collapsed;
        FullscreenButton.Visibility = hasTrack ? Visibility.Visible : Visibility.Collapsed;
        if (track is null)
        {
            _currentLyricsPath = null;
            _currentAlbumArtPath = null;
            _currentLyricTrackId = null;
            _timedLyricLines = Array.Empty<LyricLine>();
            _lyricScrollVersion++;
            LyricLines.Clear();
            TrackArtImage.Source = null;
            TrackArtImage.Visibility = Visibility.Collapsed;
            BackgroundArtImage.Source = null;
            BackgroundArtImage.Visibility = Visibility.Collapsed;
            ImportLyricsButton.Visibility = Visibility.Collapsed;
            ReimportLyricsMenuItem.IsEnabled = false;
            _lyricTimer?.Stop();
            StopGlow();
            ApplyLyricsBackground(false);
            return;
        }

        TrackTitle.Text = track.Title;
        TrackArtist.Text = track.Artist;
        TrackAlbum.Text = track.Album;
        var albumArtPath = track.AlbumArtPath;
        var displayPath = !string.IsNullOrWhiteSpace(albumArtPath) &&
                         AlbumArtCache.TryGetDisplayPath(albumArtPath, _library.DataDirectory, out var cachedPath)
            ? cachedPath
            : null;
        if (!string.Equals(_currentAlbumArtPath, displayPath, StringComparison.OrdinalIgnoreCase))
        {
            _currentAlbumArtPath = displayPath;
            TrackArtImage.Source = null;
            TrackArtImage.Visibility = Visibility.Collapsed;
            BackgroundArtImage.Source = null;
            BackgroundArtImage.Visibility = Visibility.Collapsed;
            if (displayPath is not null)
            {
                var artwork = new BitmapImage(new Uri(displayPath, UriKind.Absolute))
                {
                    DecodePixelWidth = 512,
                    DecodePixelHeight = 512
                };
                TrackArtImage.Source = artwork;
                TrackArtImage.Visibility = Visibility.Visible;
                BackgroundArtImage.Source = artwork;
                BackgroundArtImage.Visibility = Visibility.Visible;
            }
        }

        ApplyLyricsBackground(BackgroundArtImage.Visibility == Visibility.Visible);
        UpdateAnimatedBackground();
        RefreshLyrics(track);
        RefreshLyricStyles();
        UpdateCurrentLyricLine(_player.Position);
        DispatcherQueue.TryEnqueue(() =>
        {
            if (IsLoaded) ScrollToCurrentLyricLine();
        });
        UpdateLyricTimerState();
    }

    private void ApplyAccentVisuals()
    {
        var settings = App.Library.State.Settings;
        var systemAccent = App.GetSystemAccentColor();
        var accent = string.IsNullOrWhiteSpace(settings.AccentColor)
            ? systemAccent
            : AccentColorHelper.Parse(settings.AccentColor, systemAccent);

        GradientStartStop.Color = AccentColorHelper.Adjust(accent, -0.72);
        var glowOne = AccentColorHelper.Adjust(accent, 0.28);
        var glowTwo = AccentColorHelper.Adjust(accent, 0.5);
        GlowOneStartStop.Color = glowOne;
        GlowOneEndStop.Color = Windows.UI.Color.FromArgb(0, glowOne.R, glowOne.G, glowOne.B);
        GlowTwoStartStop.Color = glowTwo;
        GlowTwoEndStop.Color = Windows.UI.Color.FromArgb(0, glowTwo.R, glowTwo.G, glowTwo.B);
    }

    private void UpdateLyricTimerState()
    {
        if (!IsLoaded)
        {
            _lyricTimer?.Stop();
            return;
        }

        var needsTimer = _player.IsPlaying && _timedLyricLines.Count > 0;
        if (needsTimer)
        {
            _lyricTimer?.Start();
        }
        else
        {
            _lyricTimer?.Stop();
        }
    }

    private void UpdatePlaybackControls()
    {
        Helpers.AppIcons.ApplyGlyph(PlayPauseIcon, _player.IsPlaying ? Helpers.AppIcons.Pause : Helpers.AppIcons.Play);
        ToolTipService.SetToolTip(PlayPauseButton, _player.IsPlaying ? Loc.Get("Code_Common_Pause") : Loc.Get("Code_Common_Play"));
        PlayPauseButton.IsEnabled = _player.HasCurrentTrack;
        PreviousButton.IsEnabled = _player.CurrentQueue.Count > 0;
        NextButton.IsEnabled = _player.CanGoNext;
        QueueButton.IsEnabled = _player.CurrentQueue.Count > 0;
    }

    private void PlayPauseButton_Click(object sender, RoutedEventArgs e) => _player.TogglePlayPause();

    private void PreviousButton_Click(object sender, RoutedEventArgs e) => _player.Previous();

    private void NextButton_Click(object sender, RoutedEventArgs e) => _player.Next();

    private void QueueFlyout_Opening(object sender, object e)
    {
        QueueList.ItemsSource = _player.CurrentQueue.ToList();
    }

    private void QueueList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is Track track && _player.CurrentQueue.Count > 0)
        {
            _player.PlayTracks(_player.CurrentQueue.ToList(), track);
        }
    }

    private void ApplyLyricsBackground(bool hasArtwork)
    {
        var mode = App.Library.State.Settings.LyricsBackground;
        BackgroundArtImage.Visibility = mode == LyricBackground.Cover && hasArtwork
            ? Visibility.Visible
            : Visibility.Collapsed;
        if (_currentBackgroundMode == mode)
        {
            return;
        }

        _currentBackgroundMode = mode;
        CoverOverlay.Visibility = mode == LyricBackground.Cover ? Visibility.Visible : Visibility.Collapsed;
        GradientBackground.Visibility = mode == LyricBackground.Gradient ? Visibility.Visible : Visibility.Collapsed;
        SolidBackground.Visibility = mode == LyricBackground.Solid ? Visibility.Visible : Visibility.Collapsed;
        AnimatedBackground.Visibility = mode == LyricBackground.Animated ? Visibility.Visible : Visibility.Collapsed;
    }

    private Storyboard? _glow;

    private void StopGlow()
    {
        _glow?.Stop();
        _glow = null;
    }

    private void UpdateAnimatedBackground()
    {
        if (!IsLoaded || !Motion.Enabled || AnimatedBackground.Visibility != Visibility.Visible)
        {
            StopGlow();
            return;
        }
        if (!_player.IsPlaying)
        {
            _glow?.Pause();
            return;
        }
        if (_glow != null)
        {
            _glow.Resume();
            return;
        }

        // Independent opacity animations run without polling the playback clock.
        var glow = new Storyboard { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
        void Add(UIElement target, double start, double end)
        {
            var pulse = new DoubleAnimation
            {
                From = start, To = end, Duration = TimeSpan.FromSeconds(3.6),
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            Storyboard.SetTarget(pulse, target);
            Storyboard.SetTargetProperty(pulse, "Opacity");
            glow.Children.Add(pulse);
        }
        Add(GlowOne, 0.25, 0.46);
        Add(GlowTwo, 0.30, 0.16);
        _glow = glow;
        glow.Begin();
    }

    private void RefreshLyricStyles()
    {
        foreach (var line in LyricLines)
        {
            line.RefreshStyle();
        }

        for (var index = 0; index < LyricLines.Count; index++)
        {
            if (LyricsList.ContainerFromIndex(index) is ListViewItem container)
            {
                ApplyLyricAlignment(container);
            }
        }
    }

    private void LyricsList_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.ItemContainer is ListViewItem container)
        {
            ApplyLyricAlignment(container);
        }
    }

    private void ApplyLyricAlignment(ListViewItem container)
    {
        var textBlock = FindVisualChild<TextBlock>(container);
        if (textBlock is null)
        {
            return;
        }

        textBlock.TextAlignment = App.Library.State.Settings.LyricsAlignment switch
        {
            LyricAlignment.Left => TextAlignment.Left,
            LyricAlignment.Right => TextAlignment.Right,
            _ => TextAlignment.Center
        };
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match)
            {
                return match;
            }

            var descendant = FindVisualChild<T>(child);
            if (descendant is not null)
            {
                return descendant;
            }
        }

        return null;
    }

    private void RefreshLyrics(Track track)
    {
        var lyricsPath = _lyrics.FindLyricsPath(track);
        if (string.Equals(_currentLyricTrackId, track.Id, StringComparison.Ordinal) &&
            string.Equals(_currentLyricsPath, lyricsPath, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _currentLineIndex = -1;
        _lyricScrollVersion++;
        _currentLineStoryboard?.Stop();
        _currentLineStoryboard = null;
        LyricLines.Clear();
        var loaded = true;
        try
        {
            _timedLyricLines = lyricsPath is null
                ? Array.Empty<LyricLine>()
                : _lyrics.GetLyricLines(track);
            var settings = App.Library.State.Settings;
            if (_timedLyricLines.Count > 0)
            {
                foreach (var line in _timedLyricLines)
                {
                    LyricLines.Add(new LyricDisplayLine(line.Text, settings, line.Translation, line.Romanization));
                }
            }
            else if (lyricsPath is not null)
            {
                foreach (var line in LyricsService.ParseLrc(File.ReadAllText(lyricsPath)))
                {
                    LyricLines.Add(new LyricDisplayLine(line, settings));
                }
            }
        }
        catch
        {
            // A temporarily unavailable or malformed LRC must not crash the
            // player. Leave the cache empty so the next refresh can retry.
            _timedLyricLines = Array.Empty<LyricLine>();
            loaded = false;
        }

        if (loaded)
        {
            _currentLyricTrackId = track.Id;
            _currentLyricsPath = lyricsPath;
        }
        else
        {
            _currentLyricTrackId = null;
            _currentLyricsPath = null;
        }

        var hasLyrics = LyricLines.Count > 0;
        LyricsEmptyState.Visibility = hasLyrics ? Visibility.Collapsed : Visibility.Visible;
        LyricsList.Visibility = hasLyrics ? Visibility.Visible : Visibility.Collapsed;
        ImportLyricsButton.Visibility = hasLyrics ? Visibility.Collapsed : Visibility.Visible;
        ImportLyricsButton.Content = Loc.Get("Code_NowPlayingPage_ImportLyrics");
        ReimportLyricsMenuItem.IsEnabled = hasLyrics;
    }

    private void UpdateCurrentLyricLine(TimeSpan position)
    {
        if (!IsLoaded || LyricLines.Count == 0)
        {
            return;
        }

        position += TimeSpan.FromMilliseconds(App.Library.State.Settings.LyricsOffsetMs);
        var index = -1;
        if (_timedLyricLines.Count > 0)
        {
            var low = 0;
            var high = _timedLyricLines.Count - 1;
            while (low <= high)
            {
                var middle = low + (high - low) / 2;
                if (_timedLyricLines[middle].Time <= position)
                {
                    index = middle;
                    low = middle + 1;
                }
                else
                {
                    high = middle - 1;
                }
            }
        }
        else
        {
            index = 0;
        }

        if (index != _currentLineIndex)
        {
            if (_currentLineIndex >= 0 && _currentLineIndex < LyricLines.Count)
            {
                LyricLines[_currentLineIndex].IsCurrent = false;
            }

            _currentLineIndex = index;
            for (var lineIndex = 0; lineIndex < LyricLines.Count; lineIndex++)
            {
                LyricLines[lineIndex].Distance = Math.Abs(lineIndex - index);
                LyricLines[lineIndex].IsPast = index >= 0 && lineIndex < index;
            }

            if (index >= 0 && index < LyricLines.Count)
            {
                LyricLines[index].IsCurrent = true;
                ScrollToCurrentLyricLine();
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (IsLoaded && index == _currentLineIndex && LyricsList.ContainerFromIndex(index) is ListViewItem item)
                    {
                        AnimateCurrentLine(item);
                    }
                });
            }
        }

        if (index >= 0 && index < LyricLines.Count && _timedLyricLines.Count > 0)
        {
            var start = _timedLyricLines[index].Time;
            var end = index + 1 < _timedLyricLines.Count
                ? _timedLyricLines[index + 1].Time
                : start + TimeSpan.FromSeconds(5);
            var duration = end - start;
            var progress = duration > TimeSpan.Zero ? (position - start).TotalMilliseconds / duration.TotalMilliseconds : 1;
            LyricLines[index].Progress = Math.Clamp(progress, 0, 1);
        }
    }

    private void LyricsList_Loaded(object sender, RoutedEventArgs e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (IsLoaded) ScrollToCurrentLyricLine();
        });
    }

    private void ScrollToCurrentLyricLine()
    {
        if (!IsLoaded) return;
        var index = _currentLineIndex;
        var version = ++_lyricScrollVersion;
        DispatcherQueue.TryEnqueue(() => ScrollToCurrentLyricLineCore(index, version));
    }

    private void ScrollToCurrentLyricLineCore(int index, int version)
    {
        if (!IsLoaded || version != _lyricScrollVersion || index < 0 || index >= LyricLines.Count)
        {
            return;
        }

        if (LyricsList.ContainerFromIndex(index) is ListViewItem item)
        {
            CenterCurrentLyricLine(item);
            return;
        }

        LyricsList.ScrollIntoView(LyricLines[index], ScrollIntoViewAlignment.Default);
        DispatcherQueue.TryEnqueue(
            DispatcherQueuePriority.Low,
            () =>
            {
                if (IsLoaded && version == _lyricScrollVersion && LyricsList.ContainerFromIndex(index) is ListViewItem realizedItem)
                {
                    CenterCurrentLyricLine(realizedItem);
                }
            });
    }

    private void CenterCurrentLyricLine(ListViewItem item)
    {
        var scrollViewer = FindVisualChild<ScrollViewer>(LyricsList);
        if (scrollViewer is null)
        {
            return;
        }

        var transform = item.TransformToVisual(scrollViewer);
        var point = transform.TransformPoint(new Point(0, 0));
        var position = Math.Clamp(App.Library.State.Settings.LyricsActiveLinePosition, 0.1, 0.9);
        var target = scrollViewer.VerticalOffset + point.Y - scrollViewer.ActualHeight * position;
        if (Math.Abs(target - scrollViewer.VerticalOffset) > 1)
            scrollViewer.ChangeView(null, Math.Max(0, target), null, !Motion.Enabled);
    }

    private void LyricsList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not LyricDisplayLine line)
        {
            return;
        }

        var index = LyricLines.IndexOf(line);
        if (index >= 0 && index < _timedLyricLines.Count)
        {
            var target = _timedLyricLines[index].Time - TimeSpan.FromMilliseconds(App.Library.State.Settings.LyricsOffsetMs);
            _player.Seek(target);
        }
    }

    private void LyricTimer_Tick(object? sender, object e)
    {
        if (!IsLoaded || !_player.IsPlaying || _player.CurrentTrack is null)
        {
            _lyricTimer?.Stop();
            return;
        }

        var position = _lyricPositionAnchor + (DateTimeOffset.UtcNow - _lyricPositionTime);
        if (_player.Duration > TimeSpan.Zero && position > _player.Duration)
        {
            position = _player.Duration;
        }

        UpdateCurrentLyricLine(position);
    }

    private void AnimateCurrentLine(ListViewItem container)
    {
        _currentLineStoryboard?.Stop();
        _currentLineStoryboard = null;
        var effect = App.Library.State.Settings.LyricsTransition;
        var content = FindVisualChild<StackPanel>(container);
        if (content is null)
        {
            return;
        }

        if (content.RenderTransform is not CompositeTransform transform)
        {
            transform = new CompositeTransform();
            content.RenderTransform = transform;
        }

        transform.TranslateX = 0;
        transform.TranslateY = 0;
        transform.ScaleX = 1;
        transform.ScaleY = 1;
        content.Opacity = 1;
        if (!Motion.Enabled || effect == LyricTransition.None)
        {
            return;
        }

        var storyboard = new Storyboard();
        var duration = TimeSpan.FromMilliseconds(effect == LyricTransition.Scale ? 300 : 235);
        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        var opacity = new DoubleAnimation
        {
            From = 0.62,
            To = 1,
            Duration = duration,
            EasingFunction = easing
        };
        Storyboard.SetTarget(opacity, content);
        Storyboard.SetTargetProperty(opacity, "Opacity");
        storyboard.Children.Add(opacity);

        if (effect == LyricTransition.Slide)
        {
            var slide = new DoubleAnimation
            {
                From = 6,
                To = 0,
                Duration = duration,
                EasingFunction = easing
            };
            Storyboard.SetTarget(slide, content);
            Storyboard.SetTargetProperty(slide, "(UIElement.RenderTransform).(CompositeTransform.TranslateX)");
            storyboard.Children.Add(slide);
        }
        else if (effect == LyricTransition.Scale)
        {
            var scaleX = new DoubleAnimation
            {
                From = 0.98,
                To = 1,
                Duration = duration,
                EasingFunction = easing
            };
            var scaleY = new DoubleAnimation
            {
                From = 0.98,
                To = 1,
                Duration = duration,
                EasingFunction = easing
            };
            Storyboard.SetTarget(scaleX, content);
            Storyboard.SetTarget(scaleY, content);
            Storyboard.SetTargetProperty(scaleX, "(UIElement.RenderTransform).(CompositeTransform.ScaleX)");
            Storyboard.SetTargetProperty(scaleY, "(UIElement.RenderTransform).(CompositeTransform.ScaleY)");
            storyboard.Children.Add(scaleX);
            storyboard.Children.Add(scaleY);
        }

        _currentLineStoryboard = storyboard;
        storyboard.Begin();
    }

    private async void ImportLyrics_Click(object sender, RoutedEventArgs e) => await ImportLyricsForCurrentTrackAsync();

    private async void ReimportLyrics_Click(object sender, RoutedEventArgs e) => await ImportLyricsForCurrentTrackAsync();

    private async Task ImportLyricsForCurrentTrackAsync()
    {
        if (!IsLoaded || _player.CurrentTrack is not Track track)
        {
            return;
        }

        try
        {
            var lyricsPath = FileDialogService.PickFile(
                WindowNative.GetWindowHandle(App.MainWindow),
                Loc.Get("Code_NowPlayingPage_ChooseLyricsFile"),
                Loc.Get("Code_NowPlayingPage_LrcLyricsFiles"),
                "*.lrc");
            if (lyricsPath is null)
            {
                return;
            }

            await _lyrics.ImportLyricsAsync(track, lyricsPath);
            if (!IsLoaded) return;
            _currentLyricTrackId = null;
            _currentLyricsPath = null;
            Refresh();
        }
        catch (Exception exception)
        {
            if (!IsLoaded || XamlRoot is null) return;
            var dialog = new ContentDialog
            {
                RequestedTheme = ActualTheme,
                XamlRoot = XamlRoot,
                Title = Loc.Get("Code_NowPlayingPage_CannotImportLyrics"),
                Content = exception.Message,
                CloseButtonText = Loc.Get("Code_Common_OK")
            };
            await dialog.ShowAsync();
        }
    }

    private void LyricsEffectSettings_Click(object sender, RoutedEventArgs e)
    {
        if (App.MainWindow is MainWindow mainWindow)
        {
            mainWindow.ShowLyricsEffectSettings();
        }
    }

    private void Fullscreen_Click(object sender, RoutedEventArgs e)
    {
        if (App.MainWindow is MainWindow mainWindow)
        {
            mainWindow.ToggleFullscreen();
            UpdateFullscreenButton();
        }
    }

    private void UpdateFullscreenButton()
    {
        var isFullscreen = App.MainWindow is MainWindow { IsFullscreen: true };
        FullscreenIcon.Symbol = isFullscreen ? Symbol.BackToWindow : Symbol.FullScreen;
        ToolTipService.SetToolTip(FullscreenButton, isFullscreen
            ? Loc.Get("Code_NowPlayingPage_ExitFullscreen")
            : Loc.Get("Code_NowPlayingPage_EnterFullscreen"));
    }

    private void ShuffleAll_Click(object sender, RoutedEventArgs e)
    {
        var tracks = _library.State.Tracks.ToList();
        if (tracks.Count == 0)
        {
            ShowLibraryRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        _player.PlayShuffled(tracks);
    }
}
