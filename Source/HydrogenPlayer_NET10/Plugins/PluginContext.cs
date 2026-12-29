using HydrogenPlayer.Plugins.Abstractions;
using HydrogenPlayer.Services;

namespace HydrogenPlayer.Plugins;

internal sealed class PluginContext : IPluginContext
{
    private readonly MusicLibraryService _library;
    private readonly PlaybackService _playback;

    public PluginContext(
        string hostVersion,
        string dataDirectory,
        string pluginDirectory,
        MusicLibraryService library,
        PlaybackService playback,
        IPluginLogger log,
        IPluginSettings settings)
    {
        HostVersion = hostVersion;
        DataDirectory = dataDirectory;
        PluginDirectory = pluginDirectory;
        _library = library;
        _playback = playback;
        Log = log;
        Settings = settings;
    }

    public string HostVersion { get; }
    public string DataDirectory { get; }
    public string PluginDirectory { get; }
    public IPluginLogger Log { get; }
    public IPluginSettings Settings { get; }
    public IReadOnlyList<TrackInfo> Library => PluginSnapshots.CreateLibrary(_library);
    public PlaybackSnapshot Playback => PluginSnapshots.CreatePlayback(_playback);

    public event EventHandler<TrackChangedEventArgs>? TrackChanged;
    public event EventHandler<PlaybackStateChangedEventArgs>? PlaybackStateChanged;
    public event EventHandler<LibraryChangedEventArgs>? LibraryChanged;
    public event EventHandler<PlaybackErrorEventArgs>? PlaybackError;

    internal void RaiseTrackChanged(TrackInfo? track) =>
        Raise(TrackChanged, new TrackChangedEventArgs(track));

    internal void RaisePlaybackStateChanged(PlaybackSnapshot snapshot) =>
        Raise(PlaybackStateChanged, new PlaybackStateChangedEventArgs(snapshot));

    internal void RaiseLibraryChanged(LibraryChangedEventArgs args) =>
        Raise(LibraryChanged, args);

    internal void RaisePlaybackError(string message) =>
        Raise(PlaybackError, new PlaybackErrorEventArgs(message));

    private void Raise<TEventArgs>(EventHandler<TEventArgs>? handlers, TEventArgs args)
        where TEventArgs : EventArgs
    {
        if (handlers is null)
            return;
        foreach (EventHandler<TEventArgs> handler in handlers.GetInvocationList())
        {
            try
            {
                handler(this, args);
            }
            catch (Exception exception)
            {
                Log.Error("Plugin event handler failed.", exception);
            }
        }
    }
}
