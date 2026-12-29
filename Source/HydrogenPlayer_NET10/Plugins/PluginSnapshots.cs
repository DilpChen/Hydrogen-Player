using HydrogenPlayer.Models;
using HydrogenPlayer.Plugins.Abstractions;
using HydrogenPlayer.Services;

namespace HydrogenPlayer.Plugins;

internal static class PluginSnapshots
{
    public static TrackInfo? CreateTrack(Track? track) => track is null ? null : new TrackInfo(
        track.Id,
        track.FilePath,
        track.Title,
        track.Artist,
        track.Album,
        track.Duration,
        track.IsFavorite);

    public static PlaybackSnapshot CreatePlayback(PlaybackService playback) => new(
        CreateTrack(playback.CurrentTrack),
        playback.IsPlaying,
        playback.Position,
        playback.Duration,
        playback.Volume,
        playback.IsShuffleEnabled,
        playback.RepeatMode.ToString());

    public static IReadOnlyList<TrackInfo> CreateLibrary(MusicLibraryService library) =>
        library.State.Tracks.Select(track => CreateTrack(track)!).ToArray();
}
