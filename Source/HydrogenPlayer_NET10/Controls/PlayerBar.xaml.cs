using System.ComponentModel;
using HydrogenPlayer.Helpers;
using HydrogenPlayer.Models;
using HydrogenPlayer.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.System;

namespace HydrogenPlayer.Controls;

public sealed partial class PlayerBar : UserControl
{
    private readonly PlaybackService _player = App.Player;
    private readonly MusicLibraryService _library = App.Library;
    private bool _updatingSliders;
    private bool _isSeeking;
    private bool _isPointerOverSeek;
    private double _lastVolume = 0.7;
    private string? _currentAlbumArtPath;
    private string? _shownTrack;
    private Microsoft.UI.Xaml.Media.Animation.Storyboard? _trackReveal;

    public event EventHandler? OpenNowPlayingRequested;
    public FrameworkElement TimerButtonElement => TimerButton;

    public void SetTimerToolTip(string text) => ToolTipService.SetToolTip(TimerButton, text);

    public PlayerBar()
    {
        InitializeComponent();
        _lastVolume = _player.Volume > 0 ? _player.Volume : 0.7;
        Refresh();
    }

    private void PlayerBar_Loaded(object sender, RoutedEventArgs e)
    {
        _player.PropertyChanged += Player_PropertyChanged;
        _library.LibraryChanged += Library_LibraryChanged;
        UpdateResponsiveLayout(ActualWidth);
        Refresh();
    }

    private void PlayerBar_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateResponsiveLayout(e.NewSize.Width);
        UpdateSeekVisuals();
    }

    private void UpdateResponsiveLayout(double width)
    {
        var compact = width < 1150;
        var tight = width < 950;
        TrackMetaPanel.MaxWidth = compact ? 150 : 230;
        FavoriteButton.Visibility = tight ? Visibility.Collapsed : Visibility.Visible;
        TimePanel.Visibility = width < 720 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void PlayerBar_Unloaded(object sender, RoutedEventArgs e)
    {
        _player.PropertyChanged -= Player_PropertyChanged;
        _library.LibraryChanged -= Library_LibraryChanged;
    }

    private void Library_LibraryChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(Refresh);

    private void Player_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (e.PropertyName is nameof(PlaybackService.Position) or nameof(PlaybackService.Duration))
            {
                RefreshProgress();
                return;
            }

            if (e.PropertyName == nameof(PlaybackService.Volume))
            {
                RefreshVolume();
                return;
            }

            if (e.PropertyName is nameof(PlaybackService.CurrentTrack) or
                nameof(PlaybackService.IsPlaying) or
                nameof(PlaybackService.IsShuffleEnabled) or
                nameof(PlaybackService.CanGoNext) or nameof(PlaybackService.CurrentQueue) or
                nameof(PlaybackService.RepeatMode))
            {
                Refresh();
            }
        });
    }

    private void Refresh()
    {
        if (_updatingSliders)
        {
            return;
        }

        PreviousButton.IsEnabled = _player.CurrentQueue.Count > 0;
        NextButton.IsEnabled = _player.CanGoNext;
        AppIcons.ApplyGlyph(PlayIcon, _player.IsPlaying ? AppIcons.Pause : AppIcons.Play);
        if (_shownTrack != _player.CurrentTrack?.Id)
        {
            _trackReveal?.Stop();
            if (_shownTrack != null && _player.HasCurrentTrack && IsLoaded)
                _trackReveal = Motion.Reveal(TrackMetaPanel, 5, 150);
            _shownTrack = _player.CurrentTrack?.Id;
        }
        TrackTitleText.Text = _player.CurrentTrackTitle;
        TrackArtistText.Text = _player.CurrentTrackArtist;
        AppIcons.ApplyGlyph(FavoriteIcon, _player.CurrentTrack?.IsFavorite == true ? AppIcons.StarFilled : AppIcons.Star);
        var albumArtPath = _player.CurrentTrack?.AlbumArtPath;
        var displayPath = !string.IsNullOrWhiteSpace(albumArtPath) &&
                         AlbumArtCache.TryGetDisplayPath(albumArtPath, _library.DataDirectory, out var cachedPath)
            ? cachedPath
            : null;
        if (!string.Equals(_currentAlbumArtPath, displayPath, StringComparison.OrdinalIgnoreCase))
        {
            _currentAlbumArtPath = displayPath;
            TrackArtImage.Source = null;
            TrackArtImage.Visibility = Visibility.Collapsed;
            if (displayPath is not null)
            {
                TrackArtImage.Source = new BitmapImage(new Uri(displayPath, UriKind.Absolute))
                {
                    DecodePixelWidth = 96,
                    DecodePixelHeight = 96
                };
                TrackArtImage.Visibility = Visibility.Visible;
            }
        }

        ShuffleButton.Opacity = _player.IsShuffleEnabled ? 1 : 0.45;
        RepeatIcon.Symbol = _player.RepeatMode switch
        {
            RepeatMode.One => Symbol.RepeatOne,
            RepeatMode.All => Symbol.RepeatAll,
            _ => Symbol.RepeatAll
        };
        RepeatButton.Opacity = _player.RepeatMode != RepeatMode.Off ? 1 : 0.45;
        var volumeGlyph = _player.Volume <= 0 ? AppIcons.SpeakerMuted : AppIcons.Speaker;
        AppIcons.ApplyGlyph(VolumeIcon, volumeGlyph);
        AppIcons.ApplyGlyph(VolumeMuteIcon, volumeGlyph);
        VolumeText.Text = $"{Math.Round(_player.Volume * 100)}%";

        _updatingSliders = true;
        VolumeSlider.Value = _player.Volume;
        _updatingSliders = false;

        if (QueueFlyout.IsOpen)
        {
            QueueList.ItemsSource = _player.CurrentQueue;
        }

        RefreshProgress();
    }

    private void RefreshVolume()
    {
        var volumeGlyph = _player.Volume <= 0 ? AppIcons.SpeakerMuted : AppIcons.Speaker;
        AppIcons.ApplyGlyph(VolumeIcon, volumeGlyph);
        AppIcons.ApplyGlyph(VolumeMuteIcon, volumeGlyph);
        VolumeText.Text = $"{Math.Round(_player.Volume * 100)}%";
        _updatingSliders = true;
        VolumeSlider.Value = _player.Volume;
        _updatingSliders = false;
    }

    private void RefreshProgress()
    {
        ElapsedText.Text = FormatTime(_player.Position);
        DurationText.Text = FormatTime(_player.Duration);
        UpdateSeekVisuals();
    }

    private void UpdateSeekVisuals()
    {
        var width = SeekTrack.ActualWidth;
        if (width <= 0)
        {
            return;
        }

        var maximum = Math.Max(1, _player.Duration.TotalSeconds);
        var ratio = Math.Clamp(_player.Position.TotalSeconds / maximum, 0, 1);
        SeekFill.Width = ratio * width;
        SeekThumb.Margin = new Thickness(Math.Clamp(ratio * width - 6, 0, Math.Max(0, width - 12)), 0, 0, 0);
    }

    private void SeekTrack_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _isPointerOverSeek = true;
        UpdateSeekThumbVisibility();
    }

    private void SeekTrack_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        _isPointerOverSeek = false;
        UpdateSeekThumbVisibility();
    }

    private void SeekTrack_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        UpdateSeekToolTip(e);
        if (_isSeeking)
        {
            SeekFromPointer(e);
        }
    }

    private void SeekTrack_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_player.CurrentTrack is null)
        {
            return;
        }

        _isSeeking = true;
        SeekThumb.Visibility = Visibility.Visible;
        SeekTrack.CapturePointer(e.Pointer);
        SeekFromPointer(e);
    }

    private void SeekTrack_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        _isSeeking = false;
        SeekTrack.ReleasePointerCapture(e.Pointer);
        UpdateSeekThumbVisibility();
    }

    private void SeekTrack_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        _isSeeking = false;
        UpdateSeekThumbVisibility();
    }

    private void SeekTrack_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_player.CurrentTrack is null)
        {
            return;
        }

        var step = TimeSpan.FromSeconds(5);
        var target = e.Key switch
        {
            VirtualKey.Left or VirtualKey.Down => _player.Position - step,
            VirtualKey.Right or VirtualKey.Up => _player.Position + step,
            VirtualKey.Home => TimeSpan.Zero,
            VirtualKey.End => _player.Duration,
            _ => (TimeSpan?)null
        };
        if (target is null)
        {
            return;
        }

        _player.Seek(target.Value);
        UpdateSeekVisuals();
        e.Handled = true;
    }

    private void SeekFromPointer(PointerRoutedEventArgs e)
    {
        var width = SeekTrack.ActualWidth;
        if (width <= 0 || _player.CurrentTrack is null)
        {
            return;
        }

        var ratio = Math.Clamp(e.GetCurrentPoint(SeekTrack).Position.X / width, 0, 1);
        _player.Seek(TimeSpan.FromSeconds(ratio * _player.Duration.TotalSeconds));
        UpdateSeekVisuals();
    }

    private void UpdateSeekToolTip(PointerRoutedEventArgs e)
    {
        var width = SeekTrack.ActualWidth;
        if (width <= 0 || _player.CurrentTrack is null)
        {
            return;
        }

        var ratio = Math.Clamp(e.GetCurrentPoint(SeekTrack).Position.X / width, 0, 1);
        var hoverTime = TimeSpan.FromSeconds(ratio * _player.Duration.TotalSeconds);
        ToolTipService.SetToolTip(SeekTrack, $"{FormatTime(hoverTime)} / {FormatTime(_player.Duration)}");
    }

    private void UpdateSeekThumbVisibility()
    {
        SeekThumb.Visibility = _isSeeking || _isPointerOverSeek ? Visibility.Visible : Visibility.Collapsed;
    }

    private void TrackInfoButton_Click(object sender, RoutedEventArgs e) => OpenNowPlayingRequested?.Invoke(this, EventArgs.Empty);

    private void TimerButton_Click(object sender, RoutedEventArgs e)
    {
        if (App.MainWindow is MainWindow mainWindow)
        {
            mainWindow.ShowTimerPanel(TimerButton);
        }
    }

    private void PlayButton_Click(object sender, RoutedEventArgs e) => _player.TogglePlayPause();

    private void PreviousButton_Click(object sender, RoutedEventArgs e) => _player.Previous();

    private void NextButton_Click(object sender, RoutedEventArgs e) => _player.Next();

    private void ShuffleButton_Click(object sender, RoutedEventArgs e)
    {
        _player.ToggleShuffle();
        Refresh();
    }

    private void RepeatButton_Click(object sender, RoutedEventArgs e)
    {
        _player.CycleRepeat();
        Refresh();
    }

    private void FavoriteButton_Click(object sender, RoutedEventArgs e)
    {
        if (_player.CurrentTrack is Track track)
        {
            _library.ToggleFavorite(track);
            Refresh();
        }
    }

    private void QueueFlyout_Opening(object sender, object e)
    {
        QueueList.ItemsSource = _player.CurrentQueue;
    }

    private void QueueList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is Track track && _player.CurrentQueue.Count > 0)
        {
            _player.PlayTracks(_player.CurrentQueue, track);
        }
    }

    private void MuteButton_Click(object sender, RoutedEventArgs e)
    {
        if (_player.Volume > 0)
        {
            _lastVolume = _player.Volume;
            _player.SetVolume(0);
        }
        else
        {
            _player.SetVolume(_lastVolume);
        }

        Refresh();
    }

    private void VolumeSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_updatingSliders)
        {
            return;
        }

        _player.SetVolume(e.NewValue);
        if (e.NewValue > 0)
        {
            _lastVolume = e.NewValue;
        }
    }

    private static string FormatTime(TimeSpan time)
    {
        if (time <= TimeSpan.Zero)
        {
            return "0:00";
        }

        return time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");
    }
}
