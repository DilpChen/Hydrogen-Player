using System.Text.Json;
using HydrogenPlayer.Plugins.Abstractions;

namespace HydrogenPlayer.Plugins.PlaybackInsights;

[Plugin(
    "hydrogen.playback-insights",
    "Playback Insights",
    "1.0.0",
    Author = "DilpChen",
    Description = "Counts plays, tracks listening time, and keeps a recent play history.")]
public sealed class PlaybackInsightsPlugin : IHydrogenPlayerPlugin, IPluginPreferences, IPluginSummary
{
    private readonly object _sync = new();
    private IPluginContext _context = null!;
    private Timer? _timer;
    private StatsData _stats = new();
    private TrackInfo? _currentTrack;
    private TimeSpan _listened;
    private TimeSpan _sessionDuration;
    private DateTime _lastTick;
    private bool _counted;
    private bool _disposed;
    private int _minimumPlaySeconds = 5;
    private int _historyLimit = 500;

    private string StatsPath => Path.Combine(_context.PluginDirectory, "stats.json");
    private string HistoryPath => Path.Combine(_context.PluginDirectory, "play-history.jsonl");
    private string SummaryPath => Path.Combine(_context.PluginDirectory, "summary.txt");

    public IReadOnlyList<PluginOption> GetOptions(bool chinese) =>
    [
        new RangeOption("MinimumPlaySeconds", chinese ? "计入播放次数的最短秒数" : "Minimum play time (seconds)", 5, 1, 300),
        new RangeOption("HistoryLimit", chinese ? "最近记录上限" : "Recent history limit", 500, 10, 5000, 10)
    ];

    public string GetSummary(bool chinese)
    {
        lock (_sync)
        {
            var counts = _stats.Tracks.Values;
            var plays = counts.Sum(t => t.PlayCount);
            var time = TimeSpan.FromSeconds(counts.Sum(t => t.TotalSeconds) + _listened.TotalSeconds);
            var title = chinese ? $"{plays} 次播放  ·  {counts.Count} 首歌曲" : $"{plays} plays  ·  {counts.Count} songs";
            var top = counts.OrderByDescending(t => t.PlayCount).ThenByDescending(t => t.TotalSeconds)
                .Take(5).Select(t => $"{t.PlayCount}  ·  {t.Title} — {t.Artist}");
            return string.Join(Environment.NewLine, top.Prepend($"{title}  ·  {(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}"));
        }
    }

    public void SettingsChanged()
    {
        lock (_sync)
        {
            _minimumPlaySeconds = Math.Clamp(_context.Settings.Get("MinimumPlaySeconds", 5), 1, 300);
            _historyLimit = Math.Clamp(_context.Settings.Get("HistoryLimit", 500), 10, 5000);
            _stats.RecentHistory = _stats.RecentHistory.Take(_historyLimit).ToList();
            TrySaveStatsLocked();
        }
    }

    public void Initialize(IPluginContext context)
    {
        _context = context;
        _minimumPlaySeconds = Math.Clamp(context.Settings.Get("MinimumPlaySeconds", 5), 1, 300);
        _historyLimit = Math.Clamp(context.Settings.Get("HistoryLimit", 500), 10, 5000);
        _stats = LoadStats();
        _stats.RecentHistory = _stats.RecentHistory.Take(_historyLimit).ToList();

        context.TrackChanged += OnTrackChanged;
        context.PlaybackStateChanged += OnPlaybackStateChanged;

        var playback = context.Playback;
        StartSessionLocked(playback.CurrentTrack);
        if (playback.IsPlaying)
            StartTimerLocked();

        TrySaveStatsLocked();
        context.Log.Info($"Playback Insights initialized. Minimum play time: {_minimumPlaySeconds}s.");
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
                return;
            _disposed = true;
            StopTimerLocked();
            CommitListeningLocked(DateTime.UtcNow);
            _context.TrackChanged -= OnTrackChanged;
            _context.PlaybackStateChanged -= OnPlaybackStateChanged;
            _context.Log.Info("Playback Insights stopped.");
        }
    }

    private void OnTrackChanged(object? sender, TrackChangedEventArgs e)
    {
        lock (_sync)
        {
            if (_disposed)
                return;
            var now = DateTime.UtcNow;
            CommitListeningLocked(now);
            StartSessionLocked(e.Track);
            if (_context.Playback.IsPlaying)
                StartTimerLocked();
            else
                StopTimerLocked();
        }
    }

    private void OnPlaybackStateChanged(object? sender, PlaybackStateChangedEventArgs e)
    {
        lock (_sync)
        {
            if (_disposed)
                return;
            if (!string.Equals(e.Snapshot.CurrentTrack?.Id, _currentTrack?.Id, StringComparison.OrdinalIgnoreCase))
            {
                CommitListeningLocked(DateTime.UtcNow);
                StartSessionLocked(e.Snapshot.CurrentTrack);
            }

            if (e.Snapshot.IsPlaying)
                StartTimerLocked();
            else
            {
                CommitListeningLocked(DateTime.UtcNow);
                StopTimerLocked();
            }
        }
    }

    private void OnTick(object? state)
    {
        lock (_sync)
        {
            if (_disposed)
                return;
            try
            {
                TickCore();
            }
            catch (Exception exception)
            {
                _context.Log.Error("Playback Insights tick failed.", exception);
                StopTimerLocked();
            }
        }
    }

    private void TickCore()
    {
        var playback = _context.Playback;
        if (!string.Equals(playback.CurrentTrack?.Id, _currentTrack?.Id, StringComparison.OrdinalIgnoreCase))
        {
            CommitListeningLocked(DateTime.UtcNow);
            StartSessionLocked(playback.CurrentTrack);
        }

        if (!playback.IsPlaying)
        {
            CommitListeningLocked(DateTime.UtcNow);
            StopTimerLocked();
            return;
        }

        var now = DateTime.UtcNow;
        var elapsed = now - _lastTick;
        _lastTick = now;
        if (elapsed < TimeSpan.Zero || elapsed > TimeSpan.FromSeconds(10))
            elapsed = TimeSpan.FromSeconds(1);
        _listened += elapsed;
        _sessionDuration += elapsed;

        if (!_counted && _sessionDuration.TotalSeconds >= _minimumPlaySeconds)
            CountPlayLocked(now);
    }

    private void StartSessionLocked(TrackInfo? track)
    {
        _currentTrack = track;
        _listened = TimeSpan.Zero;
        _counted = false;
        _sessionDuration = TimeSpan.Zero;
        _lastTick = DateTime.UtcNow;
    }

    private void CommitListeningLocked(DateTime now)
    {
        if (_currentTrack is null || _listened <= TimeSpan.Zero)
            return;
        var stat = GetOrCreateTrackLocked(_currentTrack);
        stat.TotalSeconds += _listened.TotalSeconds;
        stat.LastPlayedAt ??= now;
        _listened = TimeSpan.Zero;
        TrySaveStatsLocked();
    }

    private void CountPlayLocked(DateTime now)
    {
        if (_currentTrack is null || _counted)
            return;
        _counted = true;
        var stat = GetOrCreateTrackLocked(_currentTrack);
        stat.PlayCount++;
        stat.LastPlayedAt = now;
        _stats.RecentHistory.Insert(0, new PlayHistoryEntry
        {
            TrackId = stat.TrackId,
            Title = stat.Title,
            Artist = stat.Artist,
            Album = stat.Album,
            PlayedAt = now
        });
        if (_stats.RecentHistory.Count > _historyLimit)
            _stats.RecentHistory.RemoveRange(_historyLimit, _stats.RecentHistory.Count - _historyLimit);
        try
        {
            AppendHistoryLocked(_stats.RecentHistory[0]);
        }
        catch (Exception exception)
        {
            _context.Log.Error("Could not append play history.", exception);
        }
        TrySaveStatsLocked();
        _context.Log.Info($"Counted play: {stat.Title} ({stat.PlayCount}).");
    }

    private TrackStat GetOrCreateTrackLocked(TrackInfo track)
    {
        if (_stats.Tracks.TryGetValue(track.Id, out var existing))
        {
            existing.Title = track.Title;
            existing.Artist = track.Artist;
            existing.Album = track.Album;
            existing.FilePath = track.FilePath;
            return existing;
        }

        var created = new TrackStat
        {
            TrackId = track.Id,
            Title = track.Title,
            Artist = track.Artist,
            Album = track.Album,
            FilePath = track.FilePath
        };
        _stats.Tracks[track.Id] = created;
        return created;
    }

    private void StartTimerLocked()
    {
        if (_timer != null) return;
        _timer = new Timer(OnTick, null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        _lastTick = DateTime.UtcNow;
    }

    private void StopTimerLocked()
    {
        _timer?.Dispose();
        _timer = null;
    }

    private StatsData LoadStats()
    {
        if (!File.Exists(StatsPath))
            return new StatsData();
        try
        {
            return JsonSerializer.Deserialize<StatsData>(File.ReadAllText(StatsPath)) ?? new StatsData();
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            var backup = StatsPath + ".corrupt-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss");
            try
            {
                File.Move(StatsPath, backup, true);
            }
            catch
            {
            }
            _context.Log.Warn($"Stats file was corrupt and moved to {backup}.");
            return new StatsData();
        }
    }

    private void TrySaveStatsLocked()
    {
        try
        {
            SaveStatsLocked();
        }
        catch (Exception exception)
        {
            _context.Log.Error("Could not save playback statistics.", exception);
        }
    }

    private void SaveStatsLocked()
    {
        var json = JsonSerializer.Serialize(_stats, new JsonSerializerOptions { WriteIndented = true });
        AtomicWrite(StatsPath, json);
        var totalSeconds = _stats.Tracks.Values.Sum(stat => stat.TotalSeconds);
        var totalPlays = _stats.Tracks.Values.Sum(stat => stat.PlayCount);
        var lines = new List<string>
        {
            "Playback Insights",
            $"Total plays: {totalPlays}",
            $"Total listening time: {TimeSpan.FromSeconds(totalSeconds)}",
            $"Tracked songs: {_stats.Tracks.Count}",
            "",
            "Top tracks:"
        };
        lines.AddRange(_stats.Tracks.Values
            .OrderByDescending(stat => stat.PlayCount)
            .ThenByDescending(stat => stat.TotalSeconds)
            .Take(20)
            .Select(stat => $"{stat.PlayCount,4} plays | {TimeSpan.FromSeconds(stat.TotalSeconds),-12} | {stat.Title} — {stat.Artist}"));
        AtomicWrite(SummaryPath, string.Join(Environment.NewLine, lines));
    }

    private void AppendHistoryLocked(PlayHistoryEntry entry)
    {
        File.AppendAllText(HistoryPath, JsonSerializer.Serialize(entry) + Environment.NewLine);
    }

    private static void AtomicWrite(string path, string contents)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temporary, contents);
        File.Move(temporary, path, true);
    }
}

internal sealed class StatsData
{
    public int SchemaVersion { get; set; } = 1;
    public Dictionary<string, TrackStat> Tracks { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<PlayHistoryEntry> RecentHistory { get; set; } = new();
}

internal sealed class TrackStat
{
    public string TrackId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Artist { get; set; } = string.Empty;
    public string Album { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public int PlayCount { get; set; }
    public double TotalSeconds { get; set; }
    public DateTime? LastPlayedAt { get; set; }
}

internal sealed class PlayHistoryEntry
{
    public string TrackId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Artist { get; set; } = string.Empty;
    public string Album { get; set; } = string.Empty;
    public DateTime PlayedAt { get; set; }
}
