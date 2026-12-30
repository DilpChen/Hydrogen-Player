namespace HydrogenPlayer.Plugins.Abstractions;

/// <summary>
/// Stable services and read-only snapshots exposed to a plugin.
/// </summary>
public interface IPluginContext
{
    string HostVersion { get; }
    string DataDirectory { get; }
    string PluginDirectory { get; }
    IPluginLogger Log { get; }
    IPluginSettings Settings { get; }
    IReadOnlyList<TrackInfo> Library { get; }
    PlaybackSnapshot Playback { get; }

    event EventHandler<TrackChangedEventArgs>? TrackChanged;
    event EventHandler<PlaybackStateChangedEventArgs>? PlaybackStateChanged;
    event EventHandler<LibraryChangedEventArgs>? LibraryChanged;
    event EventHandler<PlaybackErrorEventArgs>? PlaybackError;
}
