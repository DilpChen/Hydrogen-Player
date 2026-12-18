using System.Text.RegularExpressions;
using HydrogenPlayer.Helpers;
using HydrogenPlayer.Models;

namespace HydrogenPlayer.Services;

public sealed class LyricsService
{
    private readonly MusicLibraryService _library;

    public LyricsService(MusicLibraryService library)
    {
        _library = library;
    }

    public string? FindLyricsPath(Track track)
    {
        if (!string.IsNullOrWhiteSpace(track.LyricsPath) && File.Exists(track.LyricsPath))
        {
            return track.LyricsPath;
        }

        var sidecarPath = Path.ChangeExtension(track.FilePath, ".lrc");
        if (File.Exists(sidecarPath))
        {
            return sidecarPath;
        }

        // Playlist entries are separate Track instances after loading JSON.
        // An imported LRC is keyed by track id, so it is valid for every copy.
        if (!string.IsNullOrWhiteSpace(track.Id))
        {
            var importedPath = Path.Combine(_library.DataDirectory, "Lyrics", $"{track.Id}.lrc");
            return File.Exists(importedPath) ? importedPath : null;
        }

        return null;
    }

    public async Task<string> ImportLyricsAsync(Track track, string sourcePath)
    {
        var directory = Path.Combine(_library.DataDirectory, "Lyrics");
        Directory.CreateDirectory(directory);
        var destinationPath = Path.Combine(directory, $"{track.Id}.lrc");
        var temporaryPath = destinationPath + $".{Guid.NewGuid():N}.tmp";
        var backupPath = destinationPath + $".{Guid.NewGuid():N}.bak";
        var hadDestination = File.Exists(destinationPath);
        var destinationMoved = false;
        var preserveBackup = false;
        List<(Track Track, string? Path)>? previousPaths = null;
        try
        {
            if (hadDestination)
            {
                File.Copy(destinationPath, backupPath, overwrite: false);
            }

            var content = await File.ReadAllTextAsync(sourcePath);
            await File.WriteAllTextAsync(temporaryPath, content);
            File.Move(temporaryPath, destinationPath, overwrite: true);
            destinationMoved = true;

            // The library and each playlist store their own Track objects. Keep
            // every copy in sync so lyrics remain visible after restart.
            var targets = _library.State.Tracks
                .Concat(_library.State.Playlists.SelectMany(playlist => playlist.Tracks))
                .Append(track)
                .Where(item => string.Equals(item.Id, track.Id, StringComparison.Ordinal))
                .Distinct()
                .ToList();
            previousPaths = targets.Select(item => (Track: item, Path: item.LyricsPath)).ToList();
            foreach (var target in targets)
            {
                target.LyricsPath = destinationPath;
            }

            _library.NotifyLibraryChanged();
            _library.CancelMaintenance();
            await _library.StopMaintenanceAsync();
            await _library.SaveAsync();
            TryDeleteFile(backupPath);
            return destinationPath;
        }
        catch
        {
            if (previousPaths is not null)
            {
                foreach (var previous in previousPaths)
                {
                    previous.Track.LyricsPath = previous.Path;
                }

                _library.NotifyLibraryChanged();
            }

            if (destinationMoved)
            {
                try
                {
                    if (hadDestination)
                    {
                        File.Move(backupPath, destinationPath, overwrite: true);
                    }
                    else
                    {
                        File.Delete(destinationPath);
                    }
                }
                catch (Exception restoreException)
                {
                    preserveBackup = true;
                    throw new IOException(
                        Loc.Format("Code_LyricsService_RestoreFailed", backupPath),
                        restoreException);
                }
            }

            throw;
        }
        finally
        {
            TryDeleteFile(temporaryPath);
            if (!preserveBackup)
            {
                TryDeleteFile(backupPath);
            }
        }
    }

    public static IReadOnlyList<string> ParseLrc(string content)
    {
        var lines = content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var result = new List<string>();
        foreach (var line in lines)
        {
            var text = StripLeadingLrcTags(line);
            if (!string.IsNullOrWhiteSpace(text))
            {
                result.Add(text);
            }
        }

        return result;
    }

    public IReadOnlyList<LyricLine> GetLyricLines(Track track)
    {
        var path = FindLyricsPath(track);
        return path is null ? Array.Empty<LyricLine>() : ParseLrcTimed(File.ReadAllText(path));
    }

    public static IReadOnlyList<LyricLine> ParseLrcTimed(string content)
    {
        var lines = content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var grouped = new Dictionary<TimeSpan, List<(string Text, string? Translation, string? Romanization)>>();
        foreach (var line in lines)
        {
            var text = StripLeadingLrcTags(line);
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            var parsed = SplitInlineTranslation(text);
            foreach (Match timestamp in Regex.Matches(line, @"\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]"))
            {
                var minutes = int.Parse(timestamp.Groups[1].Value);
                var seconds = int.Parse(timestamp.Groups[2].Value);
                var fractionText = timestamp.Groups[3].Value;
                var milliseconds = fractionText.Length switch
                {
                    0 => 0,
                    1 => int.Parse(fractionText) * 100,
                    2 => int.Parse(fractionText) * 10,
                    _ => int.Parse(fractionText.PadRight(3, '0')[..3])
                };
                var time = TimeSpan.FromMilliseconds((minutes * 60 + seconds) * 1000 + milliseconds);
                if (!grouped.TryGetValue(time, out var texts))
                {
                    texts = new List<(string Text, string? Translation, string? Romanization)>();
                    grouped[time] = texts;
                }

                texts.Add(parsed);
            }
        }

        var result = new List<LyricLine>();
        foreach (var pair in grouped.OrderBy(item => item.Key))
        {
            var hasLyricText = pair.Value.Any(item => !IsPerformerMarker(item.Text));
            var entries = (hasLyricText
                    ? pair.Value.Where(item => !IsPerformerMarker(item.Text))
                    : pair.Value)
                .ToList();
            if (entries.Count == 0)
            {
                continue;
            }

            var first = entries[0];
            var translation = first.Translation ?? (entries.Count > 1 ? entries[1].Text : null);
            var romanization = first.Romanization ?? (entries.Count > 2 ? entries[2].Text : null);
            result.Add(new LyricLine(pair.Key, first.Text, translation, romanization));
        }

        return result;
    }

    private static bool IsPerformerMarker(string text)
    {
        return text.Length > 2 && text.StartsWith('(') && text.EndsWith(')');
    }

    private static string StripLeadingLrcTags(string line)
    {
        // Only remove tag groups at the beginning of the line. Bracketed words
        // in the lyric body (for example "Hello [world]") are real content.
        var index = 0;
        while (index < line.Length)
        {
            while (index < line.Length && char.IsWhiteSpace(line[index]))
            {
                index++;
            }

            if (index >= line.Length || line[index] != '[')
            {
                break;
            }

            var closing = line.IndexOf(']', index + 1);
            if (closing < 0)
            {
                break;
            }

            index = closing + 1;
        }

        return line[index..].Trim();
    }

    private static (string Text, string? Translation, string? Romanization) SplitInlineTranslation(string text)
    {
        var match = Regex.Match(text, @"[（(]\s*翻译\s*[:：]\s*(.*?)\s*[)）]\s*$");
        if (!match.Success)
        {
            return (text, null, null);
        }

        var mainText = text.Substring(0, match.Index).Trim();
        var translation = match.Groups[1].Value.Trim();
        return (mainText, string.IsNullOrEmpty(translation) ? null : translation, null);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (System.Security.SecurityException)
        {
        }
    }
}

public sealed record LyricLine(TimeSpan Time, string Text, string? Translation = null, string? Romanization = null);
