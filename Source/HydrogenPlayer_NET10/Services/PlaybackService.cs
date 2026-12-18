using System.ComponentModel;
using System.Runtime.CompilerServices;
using HydrogenPlayer.Helpers;
using HydrogenPlayer.Models;
using Microsoft.UI.Dispatching;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;

namespace HydrogenPlayer.Services;

public sealed class PlaybackService : INotifyPropertyChanged
{
    private readonly MusicLibraryService _library;
    private MediaPlayer _player = null!;
    private readonly DispatcherQueue _dispatcherQueue;
    private List<Track> _queueTracks = new();
    private List<int> _playOrder = new();
    private int _playOrderPosition = -1;
    private Track? _currentTrack;
    private bool _isPlaying;
    private TimeSpan _position;
    private TimeSpan _duration;
    private double _volume = 0.7;
    private bool _isShuffleEnabled;
    private RepeatMode _repeatMode;
    private CancellationTokenSource? _fadeCts;
    private CancellationTokenSource? _loadCts;
    private int _loadGeneration;
    private bool _pauseFadePending;
    private bool _pauseRequested;
    private bool _isLoading;
    private bool _recentAddedForCurrentLoad;
    private bool _loadFailed;
    private bool _isDisposed;
    private long _nextPlayerId;
    private long _currentPlayerId;

    public PlaybackService(MusicLibraryService library)
    {
        _library = library;
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        _volume = Math.Clamp(library.State.Settings.Volume, 0, 1);
        _isShuffleEnabled = library.State.Settings.Shuffle;
        _repeatMode = library.State.Settings.RepeatMode;
        _player = CreatePlayer();
    }

    private MediaPlayer CreatePlayer()
    {
        var playerId = ++_nextPlayerId;
        _currentPlayerId = playerId;
        var player = new MediaPlayer
        {
            AudioCategory = MediaPlayerAudioCategory.Media,
            AutoPlay = true,
            Volume = _volume
        };
        // The id is captured per player instance. A late event from an old
        // media source can therefore never update or skip the new track.
        player.CurrentStateChanged += (_, _) =>
            OnCurrentStateChanged(playerId);
        player.MediaOpened += (_, _) => OnMediaOpened(playerId);
        player.MediaFailed += (_, args) => OnMediaFailed(playerId, args.ErrorMessage);
        player.MediaEnded += (_, _) => OnMediaEnded(playerId);
        player.PlaybackSession.PositionChanged += (_, _) => OnPositionChanged(playerId);
        player.PlaybackSession.NaturalDurationChanged += (_, _) => OnNaturalDurationChanged(playerId);

        var commands = player.CommandManager;
        commands.IsEnabled = true;
        commands.PlayReceived += (_, _) => _dispatcherQueue.TryEnqueue(() =>
        {
            if (!_isDisposed && ReferenceEquals(_player, player))
            {
                Play();
            }
        });
        commands.PauseReceived += (_, _) => _dispatcherQueue.TryEnqueue(() =>
        {
            if (!_isDisposed && ReferenceEquals(_player, player))
            {
                Pause();
            }
        });
        commands.NextReceived += (_, _) => _dispatcherQueue.TryEnqueue(() =>
        {
            if (!_isDisposed && ReferenceEquals(_player, player))
            {
                Next();
            }
        });
        commands.PreviousReceived += (_, _) => _dispatcherQueue.TryEnqueue(() =>
        {
            if (!_isDisposed && ReferenceEquals(_player, player))
            {
                Previous();
            }
        });
        return player;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler<string>? PlaybackError;

    public Track? CurrentTrack
    {
        get => _currentTrack;
        private set
        {
            if (_currentTrack == value)
            {
                return;
            }

            _currentTrack = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasCurrentTrack));
            OnPropertyChanged(nameof(CurrentTrackTitle));
            OnPropertyChanged(nameof(CurrentTrackArtist));
        }
    }

    public bool HasCurrentTrack => CurrentTrack is not null;
    public string CurrentTrackTitle => CurrentTrack?.Title ?? Loc.Get("Code_Common_NothingPlaying");
    public string CurrentTrackArtist => CurrentTrack?.Artist ?? Loc.Get("Code_PlaybackService_SelectSong");
    public IReadOnlyList<Track> CurrentQueue => _queueTracks;

    public bool IsPlaying
    {
        get => _isPlaying;
        private set
        {
            if (_isPlaying == value)
            {
                return;
            }

            _isPlaying = value;
            OnPropertyChanged();
        }
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (_isLoading == value)
            {
                return;
            }

            _isLoading = value;
            OnPropertyChanged();
        }
    }

    public TimeSpan Position
    {
        get => _position;
        private set
        {
            if (_position == value)
            {
                return;
            }

            _position = value;
            OnPropertyChanged();
        }
    }

    public TimeSpan Duration
    {
        get => _duration;
        private set
        {
            if (_duration == value)
            {
                return;
            }

            if (value <= TimeSpan.Zero &&
                CurrentTrack is { Duration: var knownDuration } &&
                knownDuration > TimeSpan.Zero)
            {
                return;
            }

            _duration = value;
            OnPropertyChanged();
        }
    }

    public double Volume
    {
        get => _volume;
        set => SetVolume(value);
    }

    public bool IsShuffleEnabled
    {
        get => _isShuffleEnabled;
        set
        {
            if (_isShuffleEnabled == value)
            {
                return;
            }

            _isShuffleEnabled = value;
            var current = CurrentQueueTrack;
            if (current is not null)
            {
                BuildPlayOrder(_queueTracks.FindIndex(track => track.Id == current.Id));
            }

            _library.State.Settings.Shuffle = value;
            _library.SaveInBackground();
            OnPropertyChanged();
        }
    }

    public RepeatMode RepeatMode
    {
        get => _repeatMode;
        private set
        {
            if (_repeatMode == value)
            {
                return;
            }

            _repeatMode = value;
            _library.State.Settings.RepeatMode = value;
            _library.SaveInBackground();
            OnPropertyChanged();
            OnPropertyChanged(nameof(RepeatText));
            OnPropertyChanged(nameof(CanGoNext));
        }
    }

    public string RepeatText => RepeatMode switch
    {
        RepeatMode.All => Loc.Get("Code_PlaybackService_RepeatAll"),
        RepeatMode.One => Loc.Get("Code_PlaybackService_RepeatOne"),
        _ => Loc.Get("Code_PlaybackService_RepeatOff")
    };

    public bool CanGoNext => _queueTracks.Count > 0 &&
                             _playOrderPosition >= 0 &&
                             (_playOrderPosition + 1 < _playOrder.Count ||
                              RepeatMode != RepeatMode.Off);

    private Track? CurrentQueueTrack => _playOrderPosition >= 0 && _playOrderPosition < _playOrder.Count
        ? _queueTracks[_playOrder[_playOrderPosition]]
        : null;

    public void ApplyLibrarySettings()
    {
        Volume = Math.Clamp(_library.State.Settings.Volume, 0, 1);
        IsShuffleEnabled = _library.State.Settings.Shuffle;
        RepeatMode = _library.State.Settings.RepeatMode;
    }

    public void PlayTracks(IReadOnlyList<Track> tracks, Track startTrack)
    {
        if (tracks.Count == 0)
        {
            return;
        }

        _queueTracks = tracks.ToList();
        var startIndex = Math.Max(0, _queueTracks.FindIndex(track => track.Id == startTrack.Id));
        BuildPlayOrder(startIndex);
        _ = LoadCurrentTrackAsync(true);
    }

    public void PlayShuffled(IReadOnlyList<Track> tracks)
    {
        if (tracks.Count == 0) return;
        var shuffled = tracks.ToList();
        ShuffleTail(shuffled, 0);
        PlayTracks(shuffled, shuffled[0]);
    }

    public void PlayTrack(Track track) => PlayTracks(new[] { track }, track);

    private void BuildPlayOrder(int startIndex)
    {
        _playOrder = Enumerable.Range(0, _queueTracks.Count).ToList();
        if (_isShuffleEnabled)
        {
            _playOrder.Remove(startIndex);
            for (var index = _playOrder.Count - 1; index > 0; index--)
            {
                var swapIndex = Random.Shared.Next(index + 1);
                (_playOrder[index], _playOrder[swapIndex]) = (_playOrder[swapIndex], _playOrder[index]);
            }

            _playOrder.Insert(0, startIndex);
        }

        _playOrderPosition = Math.Max(0, _playOrder.IndexOf(startIndex));
        OnPropertyChanged(nameof(CanGoNext));
    }

    private async Task LoadCurrentTrackAsync(bool autoPlay)
    {
        if (_isDisposed)
        {
            return;
        }

        var track = CurrentQueueTrack;
        var generation = ++_loadGeneration;
        _loadCts?.Cancel();
        _loadCts = new CancellationTokenSource();
        var cancellationToken = _loadCts.Token;
        _fadeCts?.Cancel();
        _pauseFadePending = false;
        _pauseRequested = !autoPlay;
        _recentAddedForCurrentLoad = false;
        _loadFailed = false;
        // Each load gets a fresh MediaPlayer. Events already queued by the
        // previous source carry the previous player instance and are ignored by
        // the sender check below, so they cannot skip or fail the new track.
        var previousPlayer = _player;
        _player = CreatePlayer();
        previousPlayer.CommandManager.IsEnabled = false;
        previousPlayer.Pause();
        previousPlayer.Source = null;
        previousPlayer.Dispose();
        IsPlaying = false;

        CurrentTrack = track;
        OnPropertyChanged(nameof(CurrentQueue));
        OnPropertyChanged(nameof(CanGoNext));
        IsLoading = track is not null;
        Position = TimeSpan.Zero;
        Duration = track?.Duration ?? TimeSpan.Zero;
        if (track is null)
        {
            _player.Source = null;
            return;
        }

        try
        {
            var file = await StorageFile.GetFileFromPathAsync(track.FilePath).AsTask(cancellationToken);
            if (_isDisposed || generation != _loadGeneration)
            {
                return;
            }

            var source = MediaSource.CreateFromStorageFile(file);
            var item = new MediaPlaybackItem(source);
            var displayProperties = item.GetDisplayProperties();
            displayProperties.Type = MediaPlaybackType.Music;
            displayProperties.MusicProperties.Title = track.Title;
            displayProperties.MusicProperties.Artist = track.Artist;
            displayProperties.MusicProperties.AlbumTitle = track.Album;
            item.ApplyDisplayProperties(displayProperties);

            _player.AutoPlay = !_pauseRequested && generation != _timedOutGeneration;
            _player.Source = item;
            if (!_pauseRequested && generation != _timedOutGeneration)
            {
                StartPlayback();
            }
        }
        catch (OperationCanceledException)
        {
            if (generation == _loadGeneration)
            {
                IsLoading = false;
            }
        }
        catch (Exception exception)
        {
            if (generation == _loadGeneration)
            {
                IsLoading = false;
                _loadFailed = true;
                _dispatcherQueue.TryEnqueue(() =>
                {
                    if (_isDisposed || generation != _loadGeneration)
                    {
                        return;
                    }

                    IsPlaying = false;
                    PlaybackError?.Invoke(this, exception.Message);
                });
            }
        }
    }

    public void Play()
    {
        if (_isDisposed)
        {
            return;
        }

        _timedOutGeneration = -1;
        _pauseRequested = false;
        if (CurrentTrack is null)
        {
            return;
        }

        if (_isLoading)
        {
            if (_player.Source is not null)
            {
                _player.AutoPlay = true;
                if (_player.CurrentState != MediaPlayerState.Playing)
                {
                    StartPlayback();
                }
            }

            return;
        }

        if (_loadFailed)
        {
            // The previous source failed to open (for example a temporarily
            // offline drive). Retry the whole load instead of calling Play()
            // on an empty or failed MediaPlayer source.
            _ = LoadCurrentTrackAsync(autoPlay: true);
            return;
        }

        if (_player.CurrentState == MediaPlayerState.Playing && !_pauseFadePending)
        {
            return;
        }

        StartPlayback();
    }

    public void Pause()
    {
        if (CurrentTrack is null || _isDisposed)
        {
            return;
        }

        _pauseRequested = true;
        if (_pauseFadePending || _player.CurrentState != MediaPlayerState.Playing)
        {
            return;
        }

        if (_library.State.Settings.FadeInOut)
        {
            _pauseFadePending = true;
            IsPlaying = false;
            _ = PauseWithFadeAsync();
        }
        else
        {
            _fadeCts?.Cancel();
            _player.Pause();
        }
    }

    public void TogglePlayPause()
    {
        if (_pauseFadePending)
        {
            Play();
        }
        else if (_player.CurrentState == MediaPlayerState.Playing)
        {
            Pause();
        }
        else
        {
            Play();
        }
    }

    private void StartPlayback()
    {
        if (_isDisposed || _pauseRequested)
        {
            return;
        }

        _player.AutoPlay = true;
        _pauseFadePending = false;
        if (_library.State.Settings.FadeInOut)
        {
            _ = PlayWithFadeAsync();
        }
        else
        {
            _fadeCts?.Cancel();
            _player.Volume = _volume;
            _player.Play();
        }
    }

    private async Task PlayWithFadeAsync()
    {
        var cancellation = BeginFade();
        try
        {
            if (_isDisposed)
            {
                return;
            }

            _player.Volume = 0;
            _player.Play();
            await FadeVolumeAsync(_volume, cancellation.Token, TimeSpan.FromMilliseconds(180));
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task PauseWithFadeAsync()
    {
        _pauseFadePending = true;
        IsPlaying = false;
        var cancellation = BeginFade();
        try
        {
            await FadeVolumeAsync(0, cancellation.Token, TimeSpan.FromMilliseconds(500));
            if (!_isDisposed && !cancellation.IsCancellationRequested && _player.CurrentState == MediaPlayerState.Playing)
            {
                _player.Pause();
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (ReferenceEquals(_fadeCts, cancellation))
            {
                _pauseFadePending = false;
            }
        }
    }

    private CancellationTokenSource BeginFade()
    {
        _fadeCts?.Cancel();
        var cancellation = new CancellationTokenSource();
        _fadeCts = cancellation;
        return cancellation;
    }

    private async Task FadeVolumeAsync(double target, CancellationToken cancellationToken, TimeSpan duration)
    {
        var start = _player.Volume;
        const int steps = 30;
        var delay = TimeSpan.FromMilliseconds(duration.TotalMilliseconds / steps);
        for (var step = 1; step <= steps; step++)
        {
            await Task.Delay(delay, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (_isDisposed)
            {
                return;
            }

            _player.Volume = start + (target - start) * step / steps;
        }

        cancellationToken.ThrowIfCancellationRequested();
        _player.Volume = target;
    }

    public void Next()
    {
        if (_queueTracks.Count == 0 || _playOrderPosition < 0 || _playOrder.Count == 0)
        {
            return;
        }

        if (_playOrderPosition + 1 < _playOrder.Count)
        {
            _playOrderPosition++;
            _ = LoadCurrentTrackAsync(true);
            return;
        }

        if (RepeatMode != RepeatMode.Off)
        {
            BuildPlayOrder(0);
            _ = LoadCurrentTrackAsync(true);
        }
    }

    public void Previous()
    {
        if (_queueTracks.Count == 0)
        {
            return;
        }

        if (_playOrderPosition > 0)
        {
            _playOrderPosition--;
            _ = LoadCurrentTrackAsync(true);
            return;
        }

        if (RepeatMode == RepeatMode.All)
        {
            _playOrderPosition = _playOrder.Count - 1;
            _ = LoadCurrentTrackAsync(true);
        }
        else
        {
            Seek(TimeSpan.Zero);
        }
    }

    public void PlayNext(Track track)
    {
        if (CurrentTrack is null)
        {
            PlayTrack(track);
            return;
        }

        var current = CurrentTrack;
        if (string.Equals(track.Id, current.Id, StringComparison.Ordinal))
        {
            return;
        }

        var orderedTracks = _playOrder
            .Where(index => index >= 0 && index < _queueTracks.Count)
            .Select(index => _queueTracks[index])
            .ToList();
        if (orderedTracks.Count == 0)
        {
            orderedTracks.Add(current);
        }

        orderedTracks.RemoveAll(item => item.Id == track.Id);
        var currentIndex = orderedTracks.FindIndex(item => item.Id == current.Id);
        if (currentIndex < 0)
        {
            return;
        }

        orderedTracks.Insert(Math.Min(currentIndex + 1, orderedTracks.Count), track);
        if (_isShuffleEnabled)
        {
            ShuffleTail(orderedTracks, currentIndex + 2);
        }

        _queueTracks = orderedTracks;
        _playOrder = Enumerable.Range(0, _queueTracks.Count).ToList();
        _playOrderPosition = currentIndex;
        OnPropertyChanged(nameof(CurrentQueue));
        OnPropertyChanged(nameof(CanGoNext));
    }

    private static void ShuffleTail<T>(IList<T> items, int startIndex)
    {
        for (var index = items.Count - 1; index > startIndex; index--)
        {
            var swapIndex = Random.Shared.Next(startIndex, index + 1);
            (items[index], items[swapIndex]) = (items[swapIndex], items[index]);
        }
    }

    public void RemoveTracks(HashSet<string> ids)
    {
        if (!_queueTracks.Any(track => ids.Contains(track.Id))) return;
        var ordered = _playOrder.Select(index => _queueTracks[index]).ToList();
        var position = ordered.Take(_playOrderPosition).Count(t => !ids.Contains(t.Id));
        ordered.RemoveAll(t => ids.Contains(t.Id));
        if (ordered.Count == 0)
        {
            StopAndClear();
            return;
        }

        _queueTracks = ordered;
        _playOrder = Enumerable.Range(0, ordered.Count).ToList();
        _playOrderPosition = Math.Min(position, ordered.Count - 1);
        if (CurrentTrack is { } current && ids.Contains(current.Id))
        {
            StopAfterTrack = false;
            _ = LoadCurrentTrackAsync(autoPlay: false);
            return;
        }
        OnPropertyChanged(nameof(CurrentQueue));
        OnPropertyChanged(nameof(CanGoNext));
    }

    public void StopAndClear()
    {
        _loadGeneration++;
        _loadCts?.Cancel();
        _fadeCts?.Cancel();
        _pauseFadePending = false;
        _pauseRequested = false;
        _recentAddedForCurrentLoad = false;
        _loadFailed = false;
        IsLoading = false;
        StopAfterTrack = false;
        _currentPlayerId = 0;
        if (!_isDisposed)
        {
            _player.AutoPlay = false;
            _player.Pause();
            _player.Source = null;
        }

        _queueTracks = new();
        _playOrder.Clear();
        _playOrderPosition = -1;
        CurrentTrack = null;
        Position = TimeSpan.Zero;
        Duration = TimeSpan.Zero;
        IsPlaying = false;
        OnPropertyChanged(nameof(CurrentQueue));
        OnPropertyChanged(nameof(CanGoNext));
    }

    public void Seek(TimeSpan position)
    {
        if (CurrentTrack is null)
        {
            return;
        }

        var target = position < TimeSpan.Zero ? TimeSpan.Zero : position;
        if (Duration > TimeSpan.Zero && target > Duration)
        {
            target = Duration;
        }

        _player.PlaybackSession.Position = target;
        Position = target;
    }

    public void SetVolume(double volume)
    {
        var clamped = Math.Clamp(volume, 0, 1);
        if (Math.Abs(_volume - clamped) < 0.0001)
        {
            return;
        }

        if (!_pauseFadePending)
        {
            _fadeCts?.Cancel();
        }
        _volume = clamped;
        _player.Volume = _volume;
        _library.State.Settings.Volume = _volume;
        _library.SaveInBackground();
        OnPropertyChanged(nameof(Volume));
    }

    public void ToggleShuffle() => IsShuffleEnabled = !IsShuffleEnabled;

    public void CycleRepeat()
    {
        SetRepeatMode(RepeatMode switch
        {
            RepeatMode.Off => RepeatMode.All,
            RepeatMode.All => RepeatMode.One,
            _ => RepeatMode.Off
        });
    }

    public void SetRepeatMode(RepeatMode mode) => RepeatMode = mode;

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _loadGeneration++;
        _loadCts?.Cancel();
        _fadeCts?.Cancel();
        IsLoading = false;
        _currentPlayerId = 0;
        _player.CommandManager.IsEnabled = false;
        _player.Pause();
        _player.Source = null;
        _player.Dispose();
    }

    public bool StopAfterTrack { get; set; }
    public event Action? TrackStopCompleted;
    private int _timedOutGeneration = -1;

    public void PauseForTimer()
    {
        if (_isDisposed || CurrentTrack is null) return;
        _timedOutGeneration = _loadGeneration;
        _player.AutoPlay = false;
        Pause();
        if (_isLoading && _player.Source != null)
        {
            _fadeCts?.Cancel();
            _player.Pause();
        }
    }

    private void OnMediaEnded(long playerId)
    {
        if (playerId != _currentPlayerId)
        {
            return;
        }

        var generation = _loadGeneration;
        _dispatcherQueue.TryEnqueue(() =>
        {
            if (_isDisposed || playerId != _currentPlayerId || generation != _loadGeneration)
            {
                return;
            }

            if (_pauseRequested)
            {
                IsPlaying = false;
                return;
            }

            if (StopAfterTrack)
            {
                StopAfterTrack = false;
                _player.Pause();
                Seek(TimeSpan.Zero);
                IsPlaying = false;
                TrackStopCompleted?.Invoke();
                return;
            }

            if (RepeatMode == RepeatMode.One)
            {
                _player.PlaybackSession.Position = TimeSpan.Zero;
                Position = TimeSpan.Zero;
                StartPlayback();
                return;
            }

            if (_playOrderPosition + 1 < _playOrder.Count)
            {
                _playOrderPosition++;
                _ = LoadCurrentTrackAsync(true);
            }
            else if (RepeatMode == RepeatMode.All)
            {
                BuildPlayOrder(0);
                _ = LoadCurrentTrackAsync(true);
            }
            else
            {
                IsPlaying = false;
            }
        });
    }

    private void OnCurrentStateChanged(long playerId)
    {
        if (playerId != _currentPlayerId)
        {
            return;
        }

        var generation = _loadGeneration;
        _dispatcherQueue.TryEnqueue(() =>
        {
            if (!_isDisposed && playerId == _currentPlayerId && generation == _loadGeneration)
            {
                // Read on the UI thread only after confirming this player is still alive.
                var isPlaying = _player.CurrentState == MediaPlayerState.Playing;
                if (isPlaying && _pauseRequested && !_pauseFadePending)
                {
                    _player.AutoPlay = false;
                    _player.Pause();
                    IsPlaying = false;
                    return;
                }
                IsPlaying = isPlaying;
                if (isPlaying && !_pauseRequested && !_recentAddedForCurrentLoad && CurrentTrack is { } currentTrack)
                {
                    _recentAddedForCurrentLoad = true;
                    _library.AddRecent(currentTrack);
                }
            }
        });
    }

    private void OnMediaOpened(long playerId)
    {
        if (playerId != _currentPlayerId)
        {
            return;
        }

        var generation = _loadGeneration;
        _dispatcherQueue.TryEnqueue(() =>
        {
            if (_isDisposed || playerId != _currentPlayerId || generation != _loadGeneration)
            {
                return;
            }

            Duration = _player.PlaybackSession.NaturalDuration;
            Position = _player.PlaybackSession.Position;
            IsLoading = false;
            if (_pauseRequested)
            {
                Pause();
            }

        });
    }

    private void OnMediaFailed(long playerId, string errorMessage)
    {
        if (playerId != _currentPlayerId)
        {
            return;
        }

        var generation = _loadGeneration;
        _dispatcherQueue.TryEnqueue(() =>
        {
            if (_isDisposed || playerId != _currentPlayerId || generation != _loadGeneration)
            {
                return;
            }

            IsPlaying = false;
            IsLoading = false;
            _loadFailed = true;
            PlaybackError?.Invoke(this, errorMessage);
        });
    }

    private void OnPositionChanged(long playerId)
    {
        if (playerId != _currentPlayerId)
        {
            return;
        }

        var generation = _loadGeneration;
        _dispatcherQueue.TryEnqueue(() =>
        {
            if (!_isDisposed && playerId == _currentPlayerId && generation == _loadGeneration)
            {
                Position = _player.PlaybackSession.Position;
            }
        });
    }

    private void OnNaturalDurationChanged(long playerId)
    {
        if (playerId != _currentPlayerId)
        {
            return;
        }

        var generation = _loadGeneration;
        _dispatcherQueue.TryEnqueue(() =>
        {
            if (!_isDisposed && playerId == _currentPlayerId && generation == _loadGeneration)
            {
                Duration = _player.PlaybackSession.NaturalDuration;
            }
        });
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
