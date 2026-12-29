using System.Text.Json;
using HydrogenPlayer.Plugins.Abstractions;
using HydrogenPlayer.Plugins.PlaybackInsights;

var root = Path.Combine(Path.GetTempPath(), "HydrogenPlayer.PlaybackInsights.Smoke." + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);

try
{
    var context = new FakePluginContext(root);
    context.Settings.Set("MinimumPlaySeconds", 1);
    context.Settings.Set("HistoryLimit", 20);
    var plugin = new PlaybackInsightsPlugin();
    plugin.Initialize(context);

    var first = new TrackInfo("track-1", @"C:\Music\first.mp3", "First Track", "Artist A", "Album A", TimeSpan.FromMinutes(3), false);
    context.SetTrack(first, playing: true);
    await Task.Delay(1400);
    context.SetTrack(first, playing: false);

    var second = new TrackInfo("track-2", @"C:\Music\second.mp3", "Second Track", "Artist B", "Album B", TimeSpan.FromMinutes(4), false);
    context.SetTrack(second, playing: true);
    await Task.Delay(1400);
    context.SetTrack(second, playing: false);
    plugin.Dispose();

    using var stats = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "stats.json")));
    var tracks = stats.RootElement.GetProperty("Tracks");
    var firstCount = tracks.GetProperty("track-1").GetProperty("PlayCount").GetInt32();
    var secondCount = tracks.GetProperty("track-2").GetProperty("PlayCount").GetInt32();
    var historyCount = stats.RootElement.GetProperty("RecentHistory").GetArrayLength();
    if (firstCount != 1 || secondCount != 1 || historyCount != 2)
        throw new InvalidOperationException($"Unexpected stats: first={firstCount}, second={secondCount}, history={historyCount}");

    Console.WriteLine("Playback Insights smoke test passed.");
}
finally
{
    Directory.Delete(root, true);
}

internal sealed class FakePluginContext : IPluginContext
{
    private PlaybackSnapshot _playback = new(null, false, TimeSpan.Zero, TimeSpan.Zero, 0.7, false, "Off");

    public FakePluginContext(string directory)
    {
        PluginDirectory = directory;
        DataDirectory = directory;
        Log = new FakeLogger();
        Settings = new FakeSettings();
    }

    public string HostVersion => "test";
    public string DataDirectory { get; }
    public string PluginDirectory { get; }
    public IPluginLogger Log { get; }
    public IPluginSettings Settings { get; }
    public IReadOnlyList<TrackInfo> Library => Array.Empty<TrackInfo>();
    public PlaybackSnapshot Playback => _playback;

#pragma warning disable CS0067
    public event EventHandler<LibraryChangedEventArgs>? LibraryChanged;
    public event EventHandler<PlaybackErrorEventArgs>? PlaybackError;
#pragma warning restore CS0067
    public event EventHandler<TrackChangedEventArgs>? TrackChanged;
    public event EventHandler<PlaybackStateChangedEventArgs>? PlaybackStateChanged;

    public void SetTrack(TrackInfo? track, bool playing)
    {
        _playback = _playback with { CurrentTrack = track, IsPlaying = playing, Position = TimeSpan.Zero, Duration = track?.Duration ?? TimeSpan.Zero };
        TrackChanged?.Invoke(this, new TrackChangedEventArgs(track));
        PlaybackStateChanged?.Invoke(this, new PlaybackStateChangedEventArgs(_playback));
    }
}

internal sealed class FakeLogger : IPluginLogger
{
    public void Info(string message) { }
    public void Warn(string message) { }
    public void Error(string message, Exception? exception = null) { }
}

internal sealed class FakeSettings : IPluginSettings
{
    private readonly Dictionary<string, object?> _values = new();

    public T Get<T>(string key, T defaultValue) => _values.TryGetValue(key, out var value) ? (T)value! : defaultValue;

    public void Set<T>(string key, T value) => _values[key] = value;
}
