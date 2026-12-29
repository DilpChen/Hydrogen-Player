namespace HydrogenPlayer.Plugins.Abstractions;

public sealed record TrackInfo(
    string Id,
    string FilePath,
    string Title,
    string Artist,
    string Album,
    TimeSpan Duration,
    bool IsFavorite);

public sealed record PlaybackSnapshot(
    TrackInfo? CurrentTrack,
    bool IsPlaying,
    TimeSpan Position,
    TimeSpan Duration,
    double Volume,
    bool IsShuffleEnabled,
    string RepeatMode);

public sealed class TrackChangedEventArgs : EventArgs
{
    public TrackChangedEventArgs(TrackInfo? track) => Track = track;
    public TrackInfo? Track { get; }
}

public sealed class PlaybackStateChangedEventArgs : EventArgs
{
    public PlaybackStateChangedEventArgs(PlaybackSnapshot snapshot) => Snapshot = snapshot;
    public PlaybackSnapshot Snapshot { get; }
}

public sealed class LibraryChangedEventArgs : EventArgs
{
    public LibraryChangedEventArgs(int trackCount, int playlistCount)
    {
        TrackCount = trackCount;
        PlaylistCount = playlistCount;
    }

    public int TrackCount { get; }
    public int PlaylistCount { get; }
}

public sealed class PlaybackErrorEventArgs : EventArgs
{
    public PlaybackErrorEventArgs(string message) => Message = message;
    public string Message { get; }
}
