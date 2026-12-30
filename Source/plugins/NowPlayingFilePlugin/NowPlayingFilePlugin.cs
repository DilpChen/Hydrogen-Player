using HydrogenPlayer.Plugins.Abstractions;

namespace NowPlayingFilePlugin;

[Plugin(
    "sample.now-playing-file",
    "Now Playing File",
    "1.0.0",
    Author = "DilpChen",
    Description = "Writes the current track and playback state to now-playing.txt.")]
public sealed class NowPlayingFilePlugin : IHydrogenPlayerPlugin, IPluginPreferences, IPluginSummary
{
    private IPluginContext _context = null!;

    public IReadOnlyList<PluginOption> GetOptions(bool chinese) =>
        [new ToggleOption("Compact", chinese ? "只输出歌名和歌手" : "Only title and artist", true)];
    public void SettingsChanged() => WriteCurrentState();
    public string GetSummary(bool chinese) => Path.Combine(_context.PluginDirectory, "now-playing.txt");

    public void Initialize(IPluginContext context)
    {
        _context = context;
        context.Log.Info("Now Playing File plugin initialized.");
        context.TrackChanged += OnTrackChanged;
        context.PlaybackStateChanged += OnPlaybackStateChanged;
        WriteCurrentState();
    }

    public void Dispose()
    {
        _context.TrackChanged -= OnTrackChanged;
        _context.PlaybackStateChanged -= OnPlaybackStateChanged;
        _context.Log.Info("Now Playing File plugin stopped.");
    }

    private void OnTrackChanged(object? sender, TrackChangedEventArgs e) => WriteCurrentState();

    private void OnPlaybackStateChanged(object? sender, PlaybackStateChangedEventArgs e) => WriteCurrentState();

    private void WriteCurrentState()
    {
        var playback = _context.Playback;
        var track = playback.CurrentTrack;
        var text = track is null
            ? "No track is currently loaded."
            : _context.Settings.Get("Compact", true) ? $"{track.Title} — {track.Artist}"
            : $"{track.Title}\n{track.Artist}\n{track.Album}\n{track.FilePath}\nPlaying: {playback.IsPlaying}\nPosition: {playback.Position}\nDuration: {playback.Duration}";
        File.WriteAllText(Path.Combine(_context.PluginDirectory, "now-playing.txt"), text);
    }
}
