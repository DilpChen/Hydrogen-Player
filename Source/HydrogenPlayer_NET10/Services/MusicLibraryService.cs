using System.Runtime.InteropServices.WindowsRuntime;
using System.Security.Cryptography;
using HydrogenPlayer.Helpers;
using HydrogenPlayer.Models;
using Microsoft.VisualBasic.FileIO;
using Microsoft.UI.Xaml;
using Microsoft.UI.Dispatching;
using Windows.Storage;
using Windows.Storage.FileProperties;

namespace HydrogenPlayer.Services;

public sealed record ImportProgress(int Processed, int Total, string CurrentFile);

public sealed class MusicLibraryService
{
    public static string DefaultArtistImagePath =>
        App.MainWindow is MainWindow { CurrentTheme: ElementTheme.Dark }
            ? "ms-appx:///Assets/DefaultArtist.dark.png"
            : "ms-appx:///Assets/DefaultArtist.png";

    private const int BackgroundSaveDebounceMilliseconds = 200;
    private const int MaximumScanDepth = 32;
    private const int SharedArtistImageMinimumCount = 3;

    internal static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".m4a", ".aac", ".wav", ".flac", ".ogg", ".oga", ".opus", ".wma", ".aiff", ".aif"
    };

    private readonly LibraryRepository _repository = new();
    private readonly DispatcherQueue _dispatcherQueue = DispatcherQueue.GetForCurrentThread();
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private CancellationTokenSource _shutdownCts = new();
    private Task? _initTask;
    private CancellationTokenSource? _maintenanceCts = new();
    private bool _isLoaded;
    private long _importOperationRevision;
    private long _backgroundSaveRevision;
    private long _favoriteRevision;
    private readonly object _pendingMutationLock = new();
    private readonly HashSet<Task> _pendingMutations = new();
    private readonly object _artistImageCacheSync = new();
    private readonly Dictionary<string, (long Length, long LastWriteTicks, string Hash)> _artistImageHashCache = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string>? _sharedArtistImagePaths;
    private DateTimeOffset _sharedArtistImageCacheTimestamp;

    public MusicLibraryService()
    {
        State = new LibraryState();
    }

    public LibraryState State { get; private set; }
    public IReadOnlyList<string> LastImportErrors { get; private set; } = Array.Empty<string>();
    public string DataDirectory => _repository.DataDirectory;
    public Task? MaintenanceTask { get; private set; }

    public event EventHandler? LibraryChanged;
    public event EventHandler? RecentChanged;
    public event EventHandler<Exception>? MaintenanceFailed;

    public void NotifyLibraryChanged() => LibraryChanged?.Invoke(this, EventArgs.Empty);

    public void CancelMaintenance() => _maintenanceCts?.Cancel();

    public void BeginShutdown()
    {
        _shutdownCts.Cancel();
        CancelMaintenance();
    }

    public void CancelShutdown()
    {
        if (!_shutdownCts.IsCancellationRequested)
        {
            return;
        }

        _shutdownCts.Dispose();
        _shutdownCts = new CancellationTokenSource();
    }

    public async Task StopMaintenanceAsync()
    {
        CancelMaintenance();
        if (MaintenanceTask is null)
        {
            return;
        }

        try
        {
            await MaintenanceTask;
        }
        catch
        {
        }
    }

    public Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        // Cache corruption until recovery. Navigation must not reload or back up the same file.
        if (_initTask is null || _initTask.IsCanceled ||
            (_initTask.IsFaulted && _initTask.Exception?.GetBaseException() is not CorruptLibraryException))
            _initTask = InitializeCoreAsync(cancellationToken);
        return _initTask;
    }

    private async Task InitializeCoreAsync(CancellationToken cancellationToken)
    {
        await _operationGate.WaitAsync(cancellationToken);
        try
        {
            State = await _repository.LoadAsync(cancellationToken);
            _isLoaded = true;
            LibraryChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            _operationGate.Release();
        }

        // Only check known artwork in the background. Never remove tracks on startup.
        MaintenanceTask = MaintainArtworkAsync(_maintenanceCts!.Token);
    }

    public async Task RecoverAsync(CancellationToken cancellationToken = default)
    {
        using var shutdownLinked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdownCts.Token);
        cancellationToken = shutdownLinked.Token;
        Interlocked.Increment(ref _backgroundSaveRevision);
        CancelMaintenance();
        await StopMaintenanceAsync();
        await _operationGate.WaitAsync(cancellationToken);
        try
        {
            var wasLoaded = _isLoaded;
            _isLoaded = false;
            try
            {
                State = await Task.Run(() => _repository.ResetAsync(cancellationToken), cancellationToken);
                _isLoaded = true;
                _initTask = Task.CompletedTask;
            }
            catch
            {
                _isLoaded = wasLoaded;
                throw;
            }

            LibraryChanged?.Invoke(this, EventArgs.Empty);
            RecentChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        using var shutdownLinked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdownCts.Token);
        cancellationToken = shutdownLinked.Token;
        await _operationGate.WaitAsync(cancellationToken);
        try
        {
            EnsureLoaded();
            await SaveCoreAsync(cancellationToken);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    /// <summary>
    /// Starts a settings save without blocking the UI and observes failures
    /// through the normal maintenance error channel instead of dropping the
    /// returned task.
    /// </summary>
    public void SaveInBackground()
    {
        if (_shutdownCts.IsCancellationRequested)
        {
            return;
        }

        var revision = Interlocked.Increment(ref _backgroundSaveRevision);
        TrackPendingMutation(ObserveBackgroundSaveAsync(revision));
    }

    private void TrackPendingMutation(Task task)
    {
        lock (_pendingMutationLock)
        {
            _pendingMutations.Add(task);
        }

        _ = task.ContinueWith(
            completed =>
            {
                lock (_pendingMutationLock)
                {
                    _pendingMutations.Remove(completed);
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private async Task ObserveBackgroundSaveAsync(long revision)
    {
        try
        {
            await Task.Delay(BackgroundSaveDebounceMilliseconds, _shutdownCts.Token);
            if (revision != Interlocked.Read(ref _backgroundSaveRevision))
            {
                return;
            }

            await _operationGate.WaitAsync(_shutdownCts.Token);
            try
            {
                if (revision != Interlocked.Read(ref _backgroundSaveRevision))
                {
                    return;
                }

                EnsureLoaded();
                await SaveCoreAsync(_shutdownCts.Token);
            }
            finally
            {
                _operationGate.Release();
            }
        }
        catch (OperationCanceledException) when (_shutdownCts.IsCancellationRequested)
        {
            // Shutdown cancels pending settings writes; the final snapshot is
            // handled by SaveForShutdownAsync.
        }
        catch (Exception exception)
        {
            MaintenanceFailed?.Invoke(this, exception);
        }
    }

    /// <summary>
    /// Persists the latest state during shutdown. Maintenance is cancelled
    /// first, but the save still waits for the operation gate so a cancelled
    /// maintenance transaction can finish its rollback before the snapshot is
    /// written. The cancellation token lets the close dialog give up safely
    /// instead of hanging forever or persisting an uncommitted state.
    /// </summary>
    public async Task SaveForShutdownAsync(CancellationToken cancellationToken = default)
    {
        BeginShutdown();
        Task[] pending;
        lock (_pendingMutationLock)
        {
            pending = _pendingMutations.ToArray();
        }

        if (pending.Length > 0)
        {
            await Task.WhenAll(pending).WaitAsync(cancellationToken);
        }

        await _operationGate.WaitAsync(cancellationToken);
        try
        {
            EnsureLoaded();
            // The window is already hidden. Once the commit starts, let the
            // atomic temp-file write finish instead of cancelling it midway.
            await SaveCoreAsync(CancellationToken.None);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    private async Task SaveCoreAsync(CancellationToken cancellationToken = default)
    {
        var snapshot = await CaptureStateSnapshotAsync();
        await Task.Run(() => _repository.SaveAsync(snapshot, cancellationToken), cancellationToken);
    }

    private Task<LibraryState> CaptureStateSnapshotAsync()
    {
        if (_dispatcherQueue.HasThreadAccess)
        {
            return Task.FromResult(State.Clone());
        }

        var completion = new TaskCompletionSource<LibraryState>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_dispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                completion.SetResult(State.Clone());
            }
            catch (Exception exception)
            {
                completion.SetException(exception);
            }
        }))
        {
            completion.SetException(new InvalidOperationException(Loc.Get("Code_MusicLibraryService_UIThreadSnapshotUnavailable")));
        }

        return completion.Task;
    }

    private void EnsureLoaded()
    {
        if (!_isLoaded)
        {
            throw new InvalidOperationException(Loc.Get("Code_MusicLibraryService_LibraryNotLoaded"));
        }
    }

    private long BeginImportOperation()
    {
        LastImportErrors = Array.Empty<string>();
        return Interlocked.Increment(ref _importOperationRevision);
    }

    private void EndImportOperation(long revision, List<string> errors)
    {
        if (revision == Interlocked.Read(ref _importOperationRevision))
        {
            LastImportErrors = errors.ToArray();
            if (errors.Count > 0)
            {
                try
                {
                    Directory.CreateDirectory(DataDirectory);
                    File.AppendAllText(
                        Path.Combine(DataDirectory, "errors.log"),
                        $"{DateTimeOffset.Now:O} import {revision}:{Environment.NewLine}" +
                        string.Join(Environment.NewLine, errors) + Environment.NewLine);
                }
                catch
                {
                }
            }
        }
    }

    public async Task AddFolderAsync(string path, CancellationToken cancellationToken = default)
    {
        var importRevision = BeginImportOperation();
        var importErrors = new List<string>();
        using var shutdownLinked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdownCts.Token);
        cancellationToken = shutdownLinked.Token;
        try
        {
            var normalizedPath = NormalizePath(path);
            await _operationGate.WaitAsync(cancellationToken);
            try
            {
                EnsureLoaded();
                var added = false;
                if (!State.Folders.Contains(normalizedPath, StringComparer.OrdinalIgnoreCase))
                {
                    State.Folders.Add(normalizedPath);
                    added = true;
                }

                try
                {
                    if (added)
                    {
                        await SaveCoreAsync(cancellationToken);
                        LibraryChanged?.Invoke(this, EventArgs.Empty);
                    }
                }
                catch
                {
                    if (added)
                    {
                        State.Folders.Remove(normalizedPath);
                    }

                    throw;
                }

                await ImportPathsCoreAsync(
                    new[] { normalizedPath },
                    cancellationToken: cancellationToken,
                    importErrors: importErrors);
            }
            finally
            {
                _operationGate.Release();
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            importErrors.Add(Loc.Format("Code_MusicLibraryService_AddFolderFailed", exception.Message));
            throw;
        }
        finally
        {
            EndImportOperation(importRevision, importErrors);
        }
    }

    public async Task RemoveFolderAsync(string path, CancellationToken cancellationToken = default)
    {
        using var shutdownLinked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdownCts.Token);
        cancellationToken = shutdownLinked.Token;
        var normalizedPath = NormalizePath(path);
        await _operationGate.WaitAsync(cancellationToken);
        try
        {
            EnsureLoaded();
            var index = State.Folders.ToList().FindIndex(folder => folder.Equals(normalizedPath, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                return;
            }

            var existing = State.Folders[index];
            State.Folders.RemoveAt(index);
            try
            {
                await SaveCoreAsync(cancellationToken);
                LibraryChanged?.Invoke(this, EventArgs.Empty);
            }
            catch
            {
                State.Folders.Insert(index, existing);
                throw;
            }
        }
        finally
        {
            _operationGate.Release();
        }
    }

    public async Task<int> ScanManagedFoldersAsync(CancellationToken cancellationToken = default)
    {
        var importRevision = BeginImportOperation();
        var importErrors = new List<string>();
        using var shutdownLinked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdownCts.Token);
        cancellationToken = shutdownLinked.Token;
        try
        {
            int skippedFolders;
            await _operationGate.WaitAsync(cancellationToken);
            try
            {
                EnsureLoaded();
                skippedFolders = State.Folders.Count(folder => !IsFolderAvailable(folder));
                await ScanManagedFoldersCoreAsync(cancellationToken, importErrors);
            }
            finally
            {
                _operationGate.Release();
            }
            // A user-initiated rescan should also retry tracks that were
            // imported without a cached cover, so newly supported embedded
            // tags and same-directory folder artwork can fill those in.
            await RefreshArtworkAsync(cancellationToken, retryUncached: true);
            return skippedFolders;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            importErrors.Add(Loc.Format("Code_Import_ScanFailed", exception.Message));
            throw;
        }
        finally
        {
            EndImportOperation(importRevision, importErrors);
        }
    }

    private async Task ScanManagedFoldersCoreAsync(CancellationToken cancellationToken, List<string>? importErrors = null)
    {
        var folders = State.Folders.Where(IsFolderAvailable).ToList();
        foreach (var unavailableFolder in State.Folders.Except(folders, StringComparer.OrdinalIgnoreCase))
        {
            importErrors?.Add(Loc.Format("Code_MusicLibraryService_FolderUnavailableSkipped", unavailableFolder));
        }

        if (folders.Count > 0)
        {
            await ImportPathsCoreAsync(folders, cancellationToken: cancellationToken, importErrors: importErrors);
        }
    }

    public async Task<(int Removed, int SkippedFolders)> RemoveMissingTracksAsync(CancellationToken cancellationToken = default)
    {
        using var shutdownLinked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdownCts.Token);
        cancellationToken = shutdownLinked.Token;
        await StopMaintenanceAsync();
        await _operationGate.WaitAsync(cancellationToken);
        try
        {
            EnsureLoaded();
            // A missing drive, offline share, or inaccessible folder is not proof
            // that its tracks were deleted. Keep the tracks and reclaim only unreferenced thumbnails.
            var folders = State.Folders
                .Select(path => (Path: path, IsAvailable: IsFolderAvailable(path)))
                .ToArray();
            var skippedFolders = folders.Count(folder => !folder.IsAvailable);
            if (skippedFolders > 0)
            {
                CleanupAlbumArtCache();
                return (0, skippedFolders);
            }

            var removed = State.Tracks.Select((track, index) => (Track: track, Index: index))
                .Where(item => IsTrackMissing(item.Track.FilePath, folders)).ToList();
            if (!RemoveTracksCore(removed, out var rollbackRemoval))
            {
                CleanupAlbumArtCache();
                return (0, 0);
            }

            try
            {
                await SaveCoreAsync(cancellationToken);
            }
            catch
            {
                rollbackRemoval();
                throw;
            }

            CommitTrackRemoval(removed);
            return (removed.Count, 0);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    private void CommitTrackRemoval(List<(Track Track, int Index)> removed)
    {
        App.Player.RemoveTracks(removed.Select(item => item.Track.Id).ToHashSet());
        LibraryChanged?.Invoke(this, EventArgs.Empty);
        RecentChanged?.Invoke(this, EventArgs.Empty);
        // Lyrics may be the user's only imported copy. Only thumbnails are disposable.
        try { CleanupAlbumArtCache(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MaintenanceFailed?.Invoke(this, ex);
        }
    }

    private bool RemoveTracksCore(List<(Track Track, int Index)> removedTracks, out Action rollback)
    {
        if (removedTracks.Count == 0)
        {
            rollback = static () => { };
            return false;
        }

        var missingIds = removedTracks.Select(item => item.Track.Id).ToHashSet(StringComparer.Ordinal);
        var removedPlaylistTracks = State.Playlists
            .SelectMany(playlist => playlist.Tracks
                .Select((track, index) => (Playlist: playlist, Track: track, Index: index))
                .Where(item => missingIds.Contains(item.Track.Id)))
            .ToList();
        var previousRecentTrackIds = State.RecentTrackIds.ToList();

        foreach (var item in removedTracks)
        {
            State.Tracks.Remove(item.Track);
        }

        foreach (var item in removedPlaylistTracks)
        {
            item.Playlist.Tracks.Remove(item.Track);
        }

        foreach (var id in State.RecentTrackIds.Where(missingIds.Contains).ToList())
        {
            State.RecentTrackIds.Remove(id);
        }

        rollback = () =>
        {
            foreach (var item in removedTracks.OrderBy(item => item.Index))
            {
                State.Tracks.Insert(Math.Min(item.Index, State.Tracks.Count), item.Track);
            }

            foreach (var item in removedPlaylistTracks.OrderBy(item => item.Index))
            {
                item.Playlist.Tracks.Insert(Math.Min(item.Index, item.Playlist.Tracks.Count), item.Track);
            }

            State.RecentTrackIds.Clear();
            foreach (var id in previousRecentTrackIds)
            {
                State.RecentTrackIds.Add(id);
            }
        };
        return true;
    }

    private int CleanupAlbumArtCache()
    {
        var removed = AlbumArtCache.Cleanup(DataDirectory, State.Tracks
            .Concat(State.Playlists.SelectMany(p => p.Tracks))
            .Select(track => track.AlbumArtPath)
            .Concat(State.Playlists.Select(playlist => playlist.CoverPath))
            .Concat(State.ArtistImages?.Values ?? Enumerable.Empty<string>())
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => path!));
        AlbumArtPathConverter.Clear();
        lock (_artistImageCacheSync)
        {
            _artistImageHashCache.Clear();
            _sharedArtistImagePaths = null;
        }
        return removed;
    }

    private bool IsAlbumArtPathReferenced(string path)
    {
        return State.Tracks.Any(track => string.Equals(track.AlbumArtPath, path, StringComparison.OrdinalIgnoreCase)) ||
               State.Playlists.Any(playlist =>
                   string.Equals(playlist.CoverPath, path, StringComparison.OrdinalIgnoreCase) ||
                   playlist.Tracks.Any(track => string.Equals(track.AlbumArtPath, path, StringComparison.OrdinalIgnoreCase))) ||
               State.ArtistImages.Values.Any(value => string.Equals(value, path, StringComparison.OrdinalIgnoreCase));
    }

    private bool IsLyricsPathReferenced(string path)
    {
        return State.Tracks
            .Concat(State.Playlists.SelectMany(playlist => playlist.Tracks))
            .Any(track => string.Equals(track.LyricsPath, path, StringComparison.OrdinalIgnoreCase));
    }

    private void CleanupRemovedTrackCaches(IEnumerable<Track> removedTracks)
    {
        var tracks = removedTracks.ToList();
        foreach (var albumArtPath in tracks.Select(track => track.AlbumArtPath)
                     .Where(path => !string.IsNullOrWhiteSpace(path))
                     .Select(path => path!)
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            bool isCachePath;
            try
            {
                isCachePath = AlbumArtCache.IsCachePath(albumArtPath, DataDirectory);
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or IOException)
            {
                continue;
            }

            if (isCachePath && !IsAlbumArtPathReferenced(albumArtPath))
            {
                AlbumArtCache.Delete(albumArtPath);
            }
        }

        var lyricsDirectory = Path.GetFullPath(Path.Combine(DataDirectory, "Lyrics"));
        var lyricsPrefix = Path.TrimEndingDirectorySeparator(lyricsDirectory) + Path.DirectorySeparatorChar;
        foreach (var lyricsPath in tracks.Select(track => track.LyricsPath)
                     .Where(path => !string.IsNullOrWhiteSpace(path))
                     .Select(path => path!)
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string fullLyricsPath;
            try
            {
                fullLyricsPath = Path.GetFullPath(lyricsPath);
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or IOException)
            {
                continue;
            }

            if (fullLyricsPath.StartsWith(lyricsPrefix, StringComparison.OrdinalIgnoreCase) &&
                !IsLyricsPathReferenced(lyricsPath))
            {
                TryDeleteFile(lyricsPath);
            }
        }

        AlbumArtPathConverter.Clear();
    }

    private async Task MaintainArtworkAsync(CancellationToken token)
    {
        try { await RefreshArtworkAsync(token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { MaintenanceFailed?.Invoke(this, ex); }
    }

    public async Task<int> RefreshArtworkAsync(CancellationToken token = default, bool retryUncached = false)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _shutdownCts.Token);
        token = linked.Token;
        await _operationGate.WaitAsync(token);
        (Track Track, string File, string? Art, bool Restore)[] snapshot;
        string[] roots;
        try
        {
            EnsureLoaded();
            snapshot = State.Tracks.Where(t => t.RestoreAlbumArt || (retryUncached && string.IsNullOrWhiteSpace(t.AlbumArtPath)) ||
                    (!string.IsNullOrWhiteSpace(t.AlbumArtPath) && AlbumArtCache.IsCachePath(t.AlbumArtPath, DataDirectory)))
                .Select(t => (t, t.FilePath, t.AlbumArtPath, t.RestoreAlbumArt)).ToArray();
            roots = State.Folders.ToArray();
        }
        finally { _operationGate.Release(); }

        // Do not hold the import gate while probing disks or disconnected shares.
        var changes = await Task.Run(() =>
        {
            var result = new List<(Track Track, string File, string? Art, bool Restore, bool Missing)>();
            if (snapshot.Length == 0) return result;
            var folders = roots.Select(path => (Path: path, IsAvailable: IsFolderAvailable(path))).ToArray();
            foreach (var item in snapshot)
            {
                token.ThrowIfCancellationRequested();
                var missing = IsTrackMissing(item.File, folders);
                if (missing && !item.Restore && !string.IsNullOrWhiteSpace(item.Art) && IsFolderAvailable(Path.GetDirectoryName(item.File)!))
                    result.Add((item.Track, item.File, item.Art, item.Restore, true));
                else if ((item.Restore || !File.Exists(item.Art)) && File.Exists(item.File))
                    result.Add((item.Track, item.File, item.Art, item.Restore, false));
            }
            return result;
        }, token);

        await _operationGate.WaitAsync(token);
        try
        {
            var folders = roots.Select(path => (Path: path, IsAvailable: IsFolderAvailable(path))).ToArray();
            var tracks = State.Tracks.ToHashSet();
            var copies = State.Playlists.SelectMany(p => p.Tracks).ToLookup(t => t.Id);
            var previous = new Dictionary<Track, (string? Path, bool Restore)>();
            try
            {
                foreach (var c in changes)
                {
                    token.ThrowIfCancellationRequested();
                    if (!tracks.Contains(c.Track) || c.Track.FilePath != c.File ||
                        c.Track.AlbumArtPath != c.Art || c.Track.RestoreAlbumArt != c.Restore) continue;
                    string? path = null;
                    if (c.Missing)
                    {
                        if (!IsTrackMissing(c.File, folders) ||
                            !IsFolderAvailable(Path.GetDirectoryName(c.File)!)) continue;
                    }
                    else
                    {
                        try
                        {
                            path = await ExtractAlbumArtFromPathAsync(Path.GetFullPath(c.File), token);
                        }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception) { continue; }
                        if (path == null) continue;
                    }

                    foreach (var track in copies[c.Track.Id].Prepend(c.Track))
                    {
                        if (track.AlbumArtPath != c.Art && !track.RestoreAlbumArt) continue;
                        previous.TryAdd(track, (track.AlbumArtPath, track.RestoreAlbumArt));
                        track.AlbumArtPath = path;
                        track.RestoreAlbumArt = c.Missing;
                    }
                }
                if (previous.Count > 0) await SaveCoreAsync(token);
            }
            catch
            {
                foreach (var (track, old) in previous)
                    (track.AlbumArtPath, track.RestoreAlbumArt) = old;
                throw;
            }

            token.ThrowIfCancellationRequested();
            var removed = CleanupAlbumArtCache();
            if (previous.Count > 0) NotifyLibraryChanged();
            return removed;
        }
        finally { _operationGate.Release(); }
    }

    private async Task<bool> RefreshMissingLyricsCoreAsync(CancellationToken cancellationToken)
    {
        var changed = false;
        var tracks = State.Tracks
            .Where(track => string.IsNullOrWhiteSpace(track.LyricsPath) && !File.Exists(Path.ChangeExtension(track.FilePath, ".lrc")))
            .ToList();
        foreach (var track in tracks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(track.FilePath))
            {
                continue;
            }

            try
            {
                var lyricsPath = await ExtractEmbeddedLyricsFromPathAsync(track.FilePath, cancellationToken);
                if (!string.Equals(track.LyricsPath, lyricsPath, StringComparison.OrdinalIgnoreCase))
                {
                    track.LyricsPath = lyricsPath;
                    changed = true;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                track.LyricsPath = null;
            }
        }

        return changed;
    }

    private async Task<string?> ExtractEmbeddedLyricsAsync(StorageFile file, CancellationToken cancellationToken)
    {
        string? temporaryPath = null;
        try
        {
            var properties = await file.Properties.RetrievePropertiesAsync(new[]
            {
                "System.Music.SynchronizedLyrics",
                "System.Music.Lyrics"
            });
            var lyrics = properties.TryGetValue("System.Music.SynchronizedLyrics", out var synchronizedLyrics) &&
                synchronizedLyrics is string synchronizedText &&
                !string.IsNullOrWhiteSpace(synchronizedText)
                ? synchronizedText
                : properties.TryGetValue("System.Music.Lyrics", out var plainLyrics) && plainLyrics is string plainText &&
                  !string.IsNullOrWhiteSpace(plainText)
                    ? plainText
                    : null;
            if (lyrics is null)
            {
                return null;
            }

            var directory = Path.Combine(_repository.DataDirectory, "Lyrics");
            Directory.CreateDirectory(directory);
            var outputPath = Path.Combine(directory, $"{Guid.NewGuid():N}.lrc");
            temporaryPath = outputPath + $".{Guid.NewGuid():N}.tmp";
            await File.WriteAllTextAsync(temporaryPath, lyrics, cancellationToken);
            File.Move(temporaryPath, outputPath, overwrite: true);
            return outputPath;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (temporaryPath is not null)
            {
                TryDeleteFile(temporaryPath);
            }
        }
    }

    private async Task<string?> ExtractAlbumArtAsync(StorageFile file, CancellationToken cancellationToken, Track? importing = null)
    {
        try
        {
            using var thumbnail = await file.GetThumbnailAsync(
                ThumbnailMode.MusicView, 300, ThumbnailOptions.None).AsTask(cancellationToken);
            if (thumbnail == null)
            {
                if (importing != null) importing.RestoreAlbumArt = true;
                return null;
            }
            if (thumbnail.Type != ThumbnailType.Image) return null;
            return await AlbumArtCache.StoreAsync(thumbnail, DataDirectory, cancellationToken);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception)
        {
            if (importing != null) importing.RestoreAlbumArt = true;
            return null;
        }
    }

    public async Task<IReadOnlyList<Track>> ImportPathsAsync(
        IEnumerable<string> paths,
        IProgress<ImportProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var importRevision = BeginImportOperation();
        var importErrors = new List<string>();
        using var shutdownLinked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdownCts.Token);
        cancellationToken = shutdownLinked.Token;
        try
        {
            await _operationGate.WaitAsync(cancellationToken);
            try
            {
                EnsureLoaded();
                // Keep duplicate detection and the state update in the same gate as
                // maintenance and every other mutation.
                return await ImportPathsCoreAsync(paths, progress, cancellationToken, importErrors);
            }
            finally
            {
                _operationGate.Release();
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            importErrors.Add(Loc.Format("Code_Import_ImportFailed", exception.Message));
            throw;
        }
        finally
        {
            EndImportOperation(importRevision, importErrors);
        }
    }

    private async Task<IReadOnlyList<Track>> ImportPathsCoreAsync(
        IEnumerable<string> paths,
        IProgress<ImportProgress>? progress = null,
        CancellationToken cancellationToken = default,
        List<string>? importErrors = null)
    {
        importErrors ??= new List<string>();
        var files = new List<string>();
        var visitedFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (Directory.Exists(path))
                {
                    if (!IsFolderAvailable(path))
                    {
                        importErrors.Add(Loc.Format("Code_MusicLibraryService_FolderUnavailableSkipped", path));
                        continue;
                    }

                    await CollectFilesAsync(path, files, cancellationToken, visitedFolders, importErrors, 0);
                }
                else if (File.Exists(path) && SupportedExtensions.Contains(Path.GetExtension(path)))
                {
                    files.Add(path);
                }
                else
                {
                    importErrors.Add(Loc.Format("Code_MusicLibraryService_UnsupportedOrInaccessibleFile", path));
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (UnauthorizedAccessException)
            {
                importErrors.Add(Loc.Format("Code_MusicLibraryService_FolderAuthorizationRequired", path));
            }
            catch (Exception exception)
            {
                importErrors.Add(Loc.Format("Code_MusicLibraryService_PathError", path, exception.Message));
            }
        }

        var knownPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var track in State.Tracks)
        {
            if (string.IsNullOrWhiteSpace(track.FilePath))
            {
                continue;
            }

            try
            {
                knownPaths.Add(NormalizePath(track.FilePath));
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or IOException)
            {
                importErrors.Add(Loc.Format("Code_MusicLibraryService_InvalidExistingTrackPath", track.FilePath));
            }
        }

        var imported = new List<Track>();
        for (var index = 0; index < files.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var filePath = files[index];
            progress?.Report(new ImportProgress(index, files.Count, Path.GetFileName(filePath)));
            try
            {
                var normalizedPath = NormalizePath(filePath);
                if (!knownPaths.Add(normalizedPath))
                {
                    continue;
                }

                var track = await ReadTrackFromPathAsync(filePath, cancellationToken);
                imported.Add(track);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                importErrors.Add(Loc.Format("Code_MusicLibraryService_PathError", filePath, exception.Message));
            }
        }

        if (imported.Count > 0)
        {
            foreach (var track in imported)
            {
                State.Tracks.Add(track);
            }

            try
            {
                await SaveCoreAsync(cancellationToken);
            }
            catch
            {
                foreach (var track in imported)
                {
                    State.Tracks.Remove(track);
                }

                CleanupRemovedTrackCaches(imported);
                throw;
            }

            LibraryChanged?.Invoke(this, EventArgs.Empty);
        }

        progress?.Report(new ImportProgress(files.Count, files.Count, string.Empty));
        return imported;
    }

    public IEnumerable<Track> Search(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return State.Tracks;
        }

        var term = query.Trim();
        return State.Tracks.Where(track =>
            track.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            track.Artist.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            track.Album.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            track.Genre.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(track.FilePath).Contains(term, StringComparison.OrdinalIgnoreCase));
    }

    private void QueueMutation(Func<Action?> mutate, bool notifyLibraryChanged, bool notifyRecentChanged = false)
    {
        if (_shutdownCts.IsCancellationRequested)
        {
            return;
        }

        // Maintenance reads artwork and lyrics while holding the gate. Cancel
        // it so queued UI mutations can run promptly once it unwinds.
        CancelMaintenance();
        TrackPendingMutation(RunMutationAsync(mutate, notifyLibraryChanged, notifyRecentChanged));
    }

    private async Task RunMutationAsync(Func<Action?> mutate, bool notifyLibraryChanged, bool notifyRecentChanged)
    {
        await _operationGate.WaitAsync();
        try
        {
            EnsureLoaded();
            var rollback = mutate();
            if (rollback is null)
            {
                return;
            }

            try
            {
                await SaveCoreAsync();
            }
            catch
            {
                rollback?.Invoke();
                throw;
            }

            if (notifyLibraryChanged)
            {
                LibraryChanged?.Invoke(this, EventArgs.Empty);
            }

            if (notifyRecentChanged)
            {
                RecentChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception exception)
        {
            // These APIs are synchronous for compatibility. Observe background
            // save failures and surface them instead of silently losing changes.
            MaintenanceFailed?.Invoke(this, exception);
        }
        finally
        {
            // Every queued mutation owns the gate until both its state change
            // and save have completed. Without this release, the first queued
            // mutation (for example "add to recent" on play) would permanently
            // lock the library and prevent later saves and shutdown.
            _operationGate.Release();
        }
    }

    public void ToggleFavorite(Track track)
    {
        if (!_isLoaded || _shutdownCts.IsCancellationRequested)
        {
            return;
        }

        var libraryTrack = State.Tracks.FirstOrDefault(item => item.Id == track.Id)
            ?? State.Tracks.FirstOrDefault(item =>
                !string.IsNullOrWhiteSpace(item.FilePath) &&
                string.Equals(
                    NormalizePath(item.FilePath),
                    NormalizePath(track.FilePath),
                    StringComparison.OrdinalIgnoreCase));
        if (libraryTrack is null)
        {
            return;
        }

        var favoriteRevision = ++_favoriteRevision;
        track.Id = libraryTrack.Id;
        var previousFavorite = libraryTrack.IsFavorite;
        var previousDate = libraryTrack.DateFavorited;
        var playlistValues = State.Playlists.SelectMany(playlist => playlist.Tracks)
            .Where(item => item.Id == track.Id)
            .Select(item => (Track: item, Favorite: item.IsFavorite, Date: item.DateFavorited))
            .ToList();
        var previousTrackFavorite = track.IsFavorite;
        var previousTrackDate = track.DateFavorited;

        libraryTrack.IsFavorite = !libraryTrack.IsFavorite;
        foreach (var playlistTrack in playlistValues)
        {
            playlistTrack.Track.IsFavorite = libraryTrack.IsFavorite;
            playlistTrack.Track.DateFavorited = libraryTrack.DateFavorited;
        }

        track.IsFavorite = libraryTrack.IsFavorite;
        track.DateFavorited = libraryTrack.DateFavorited;

        // Update every bound view immediately. Persistence is serialized by
        // LibraryRepository and must not hold the UI behind media maintenance.
        LibraryChanged?.Invoke(this, EventArgs.Empty);
        TrackPendingMutation(PersistFavoriteAsync(favoriteRevision, () =>
        {
            libraryTrack.IsFavorite = previousFavorite;
            libraryTrack.DateFavorited = previousDate;
            foreach (var item in playlistValues)
            {
                item.Track.IsFavorite = item.Favorite;
                item.Track.DateFavorited = item.Date;
            }

            track.IsFavorite = previousTrackFavorite;
            track.DateFavorited = previousTrackDate;
        }));
    }

    private async Task PersistFavoriteAsync(long revision, Action rollback)
    {
        CancelMaintenance();
        await StopMaintenanceAsync();
        await _operationGate.WaitAsync();
        try
        {
            await SaveCoreAsync();
        }
        catch (Exception exception)
        {
            // Only the latest toggle may roll back live state. An older save
            // failing after later toggles must not overwrite the newer choice.
            if (revision == _favoriteRevision)
            {
                rollback();
                LibraryChanged?.Invoke(this, EventArgs.Empty);
            }

            MaintenanceFailed?.Invoke(this, exception);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    public void SetFavorites(IEnumerable<Track> tracks, bool favorite)
    {
        if (!_isLoaded || _shutdownCts.IsCancellationRequested)
        {
            return;
        }

        var requested = tracks.ToList();
        var byId = State.Tracks.ToLookup(t => t.Id);
        var copies = State.Playlists.SelectMany(p => p.Tracks).ToLookup(t => t.Id);
        var changes = new List<(
            Track LibraryTrack,
            bool PreviousFavorite,
            DateTimeOffset? PreviousDate,
            List<(Track Track, bool Favorite, DateTimeOffset? Date)> PlaylistTracks,
            Track SourceTrack,
            bool SourceFavorite,
            DateTimeOffset? SourceDate)>();

        foreach (var track in requested)
        {
            var libraryTrack = byId[track.Id].FirstOrDefault()
                ?? State.Tracks.FirstOrDefault(item =>
                    !string.IsNullOrWhiteSpace(item.FilePath) &&
                    string.Equals(NormalizePath(item.FilePath), NormalizePath(track.FilePath), StringComparison.OrdinalIgnoreCase));
            if (libraryTrack is null)
            {
                continue;
            }

            track.Id = libraryTrack.Id;
            if (libraryTrack.IsFavorite == favorite)
            {
                continue;
            }

            var playlistTracks = copies[libraryTrack.Id]
                .Select(item => (Track: item, Favorite: item.IsFavorite, Date: item.DateFavorited))
                .ToList();
            changes.Add((libraryTrack, libraryTrack.IsFavorite, libraryTrack.DateFavorited,
                playlistTracks, track, track.IsFavorite, track.DateFavorited));
            libraryTrack.IsFavorite = favorite;
            foreach (var playlistTrack in playlistTracks)
            {
                playlistTrack.Track.IsFavorite = favorite;
                playlistTrack.Track.DateFavorited = libraryTrack.DateFavorited;
            }

            track.IsFavorite = favorite;
            track.DateFavorited = libraryTrack.DateFavorited;
        }

        if (changes.Count == 0)
        {
            return;
        }

        var favoriteRevision = ++_favoriteRevision;
        LibraryChanged?.Invoke(this, EventArgs.Empty);
        TrackPendingMutation(PersistFavoriteAsync(favoriteRevision, () =>
        {
            foreach (var change in changes)
            {
                change.LibraryTrack.IsFavorite = change.PreviousFavorite;
                change.LibraryTrack.DateFavorited = change.PreviousDate;
                foreach (var item in change.PlaylistTracks)
                {
                    item.Track.IsFavorite = item.Favorite;
                    item.Track.DateFavorited = item.Date;
                }

                change.SourceTrack.IsFavorite = change.SourceFavorite;
                change.SourceTrack.DateFavorited = change.SourceDate;
            }
        }));
    }

    public Playlist CreatePlaylist(string name)
    {
        var playlist = new Playlist { Name = name.Trim() };
        QueueMutation(() =>
        {
            State.Playlists.Add(playlist);
            return () => State.Playlists.Remove(playlist);
        }, notifyLibraryChanged: true);
        return playlist;
    }

    public void RenamePlaylist(string playlistId, string name)
    {
        QueueMutation(() =>
        {
            var playlist = State.Playlists.FirstOrDefault(item => item.Id == playlistId);
            if (playlist is null || string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            var previousName = playlist.Name;
            playlist.Name = name.Trim();
            return () => playlist.Name = previousName;
        }, notifyLibraryChanged: true);
    }

    public void DeletePlaylist(string playlistId)
    {
        QueueMutation(() =>
        {
            var index = State.Playlists.ToList().FindIndex(item => item.Id == playlistId);
            if (index < 0)
            {
                return null;
            }

            var playlist = State.Playlists[index];
            State.Playlists.RemoveAt(index);
            return () => State.Playlists.Insert(index, playlist);
        }, notifyLibraryChanged: true);
    }

    public string? GetArtistImagePath(string artist, IEnumerable<Track>? artistTracks = null)
    {
        if (State.ArtistImages is not null &&
            State.ArtistImages.TryGetValue(artist, out var customImage) &&
            AlbumArtCache.TryGetDisplayPath(customImage, DataDirectory, out var customDisplayPath))
        {
            return customDisplayPath;
        }

        var tracks = artistTracks ?? State.Tracks.Where(track => track.Artist.Equals(artist, StringComparison.OrdinalIgnoreCase));
        var fallback = tracks
            .Where(track => !string.IsNullOrWhiteSpace(track.AlbumArtPath))
            .OrderBy(track => track.Album, StringComparer.OrdinalIgnoreCase)
            .ThenBy(track => track.Duration)
            .ThenBy(track => track.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(track => track.FilePath, StringComparer.OrdinalIgnoreCase)
            .Select(track => track.AlbumArtPath)
            .FirstOrDefault(path => !string.IsNullOrWhiteSpace(path));
        if (string.IsNullOrWhiteSpace(fallback) ||
            !AlbumArtCache.TryGetDisplayPath(fallback, DataDirectory, out var fallbackDisplayPath))
        {
            return DefaultArtistImagePath;
        }

        // A cover shared by several artists is usually a generic audio/album
        // placeholder rather than a real artist portrait. Keep unique covers,
        // but use the Windows default user picture for shared placeholders.
        return GetSharedArtistImagePaths().Contains(fallbackDisplayPath)
            ? DefaultArtistImagePath
            : fallbackDisplayPath;
    }

    private HashSet<string> GetSharedArtistImagePaths()
    {
        lock (_artistImageCacheSync)
        {
            if (_sharedArtistImagePaths is not null &&
                DateTimeOffset.UtcNow - _sharedArtistImageCacheTimestamp < TimeSpan.FromSeconds(2))
            {
                return _sharedArtistImagePaths;
            }

            var pathsByHash = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var group in State.Tracks.GroupBy(track => track.Artist))
            {
                if (State.ArtistImages.ContainsKey(group.Key))
                {
                    continue;
                }

                var fallback = group
                    .Select(track => track.AlbumArtPath)
                    .FirstOrDefault(path => !string.IsNullOrWhiteSpace(path));
                if (string.IsNullOrWhiteSpace(fallback))
                {
                    continue;
                }

                var hash = GetArtistImageHash(fallback);
                if (hash is null)
                {
                    continue;
                }

                if (!pathsByHash.TryGetValue(hash, out var paths))
                {
                    paths = new List<string>();
                    pathsByHash.Add(hash, paths);
                }

                // Count artists, even when their artwork shares one content hash.
                paths.Add(fallback);
            }

            _sharedArtistImagePaths = pathsByHash
                .Where(pair => pair.Value.Count >= SharedArtistImageMinimumCount)
                .SelectMany(pair => pair.Value)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            _sharedArtistImageCacheTimestamp = DateTimeOffset.UtcNow;
            return _sharedArtistImagePaths;
        }
    }

    private string? GetArtistImageHash(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (_artistImageHashCache.TryGetValue(path, out var cached) &&
                cached.Length == info.Length && cached.LastWriteTicks == info.LastWriteTimeUtc.Ticks)
            {
                return cached.Hash;
            }

            using var stream = File.OpenRead(path);
            var hash = Convert.ToHexString(SHA256.HashData(stream));
            _artistImageHashCache[path] = (info.Length, info.LastWriteTimeUtc.Ticks, hash);
            return hash;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                         System.Security.SecurityException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    public async Task SetArtistImageAsync(string artist, string imagePath)
    {
        using var shutdownLinked = CancellationTokenSource.CreateLinkedTokenSource(_shutdownCts.Token);
        var cancellationToken = shutdownLinked.Token;
        await _operationGate.WaitAsync(cancellationToken);
        try
        {
            EnsureLoaded();
            State.ArtistImages ??= new(StringComparer.OrdinalIgnoreCase);
            State.ArtistImages.TryGetValue(artist, out var previousPath);
            var hadPreviousPath = State.ArtistImages.ContainsKey(artist);
            var cachedPath = await AlbumArtCache.EnsureAsync(
                imagePath,
                DataDirectory,
                cancellationToken);
            if (cachedPath is null)
            {
                return;
            }

            State.ArtistImages[artist] = cachedPath;
            AlbumArtPathConverter.Invalidate(cachedPath);
            if (!string.IsNullOrWhiteSpace(previousPath))
            {
                AlbumArtPathConverter.Invalidate(previousPath);
            }

            try
            {
                await SaveCoreAsync();
            }
            catch
            {
                if (hadPreviousPath)
                {
                    State.ArtistImages[artist] = previousPath!;
                }
                else
                {
                    State.ArtistImages.Remove(artist);
                }

                if (!string.Equals(cachedPath, previousPath, StringComparison.OrdinalIgnoreCase) &&
                    !IsAlbumArtPathReferenced(cachedPath))
                {
                    AlbumArtCache.Delete(cachedPath);
                    AlbumArtPathConverter.Invalidate(cachedPath);
                }

                throw;
            }

            LibraryChanged?.Invoke(this, EventArgs.Empty);
            if (!string.IsNullOrWhiteSpace(previousPath) &&
                AlbumArtCache.IsCachePath(previousPath, DataDirectory) &&
                !IsAlbumArtPathReferenced(previousPath))
            {
                AlbumArtCache.Delete(previousPath);
                AlbumArtPathConverter.Invalidate(previousPath);
            }
        }
        finally
        {
            _operationGate.Release();
        }
    }

    public async Task SetPlaylistCoverAsync(Playlist playlist, string imagePath)
    {
        using var shutdownLinked = CancellationTokenSource.CreateLinkedTokenSource(_shutdownCts.Token);
        var cancellationToken = shutdownLinked.Token;
        await _operationGate.WaitAsync(cancellationToken);
        try
        {
            EnsureLoaded();
            var previousPath = playlist.CoverPath;
            var cachedPath = await AlbumArtCache.EnsureAsync(
                imagePath,
                DataDirectory,
                cancellationToken);
            if (cachedPath is null)
            {
                return;
            }

            playlist.CoverPath = cachedPath;
            AlbumArtPathConverter.Invalidate(cachedPath);
            if (!string.IsNullOrWhiteSpace(previousPath))
            {
                AlbumArtPathConverter.Invalidate(previousPath);
            }

            try
            {
                await SaveCoreAsync();
            }
            catch
            {
                playlist.CoverPath = previousPath;
                if (!string.Equals(cachedPath, previousPath, StringComparison.OrdinalIgnoreCase) &&
                    !IsAlbumArtPathReferenced(cachedPath))
                {
                    AlbumArtCache.Delete(cachedPath);
                    AlbumArtPathConverter.Invalidate(cachedPath);
                }

                throw;
            }

            if (!string.IsNullOrWhiteSpace(previousPath))
            {
                AlbumArtPathConverter.Invalidate(previousPath);
                if (AlbumArtCache.IsCachePath(previousPath, DataDirectory) && !IsAlbumArtPathReferenced(previousPath))
                {
                    AlbumArtCache.Delete(previousPath);
                }
            }

            LibraryChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    public void AddToPlaylist(string playlistId, Track track)
    {
        AddToPlaylist(playlistId, new[] { track });
    }

    public void AddToPlaylist(string playlistId, IEnumerable<Track> tracks)
    {
        var requested = tracks.ToList();
        QueueMutation(() =>
        {
            var playlist = State.Playlists.FirstOrDefault(item => item.Id == playlistId);
            if (playlist is null)
            {
                return null;
            }

            var added = new List<Track>();
            var ids = playlist.Tracks.Select(t => t.Id).ToHashSet();
            var paths = playlist.Tracks.Select(t => NormalizePath(t.FilePath)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var track in requested)
            {
                if (ids.Contains(track.Id) || !paths.Add(NormalizePath(track.FilePath)))
                {
                    continue;
                }

                ids.Add(track.Id);
                playlist.Tracks.Add(track);
                added.Add(track);
            }

            return added.Count > 0 ? () =>
            {
                foreach (var track in added)
                {
                    playlist.Tracks.Remove(track);
                }
            } : null;
        }, notifyLibraryChanged: true);
    }

    public void RemoveFromPlaylist(string playlistId, IEnumerable<Track> tracks)
    {
        var selected = tracks.ToHashSet();
        QueueMutation(() =>
        {
            var playlist = State.Playlists.FirstOrDefault(item => item.Id == playlistId);
            if (playlist is null) return null;
            var removed = playlist.Tracks.Select((track, index) => (track, index))
                .Where(item => selected.Contains(item.track)).ToList();
            if (removed.Count == 0) return null;
            for (int i = removed.Count - 1; i >= 0; i--)
                playlist.Tracks.RemoveAt(removed[i].index);
            return () =>
            {
                foreach (var item in removed) playlist.Tracks.Insert(item.index, item.track);
            };
        }, notifyLibraryChanged: true);
    }

    public async Task<List<string>> RemoveTracksAsync(IReadOnlyList<Track> tracks, bool deleteFiles)
    {
        var requested = tracks.ToLookup(t => t.Id);
        var failures = new List<string>();
        await _operationGate.WaitAsync(_shutdownCts.Token);
        try
        {
            EnsureLoaded();
            var removed = State.Tracks.Select((track, index) => (Track: track, Index: index))
                .Where(item => requested.Contains(item.Track.Id)).ToList();
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (deleteFiles)
            {
                foreach (var (track, _) in removed)
                {
                    var path = NormalizePath(track.FilePath);
                    if (Path.IsPathFullyQualified(track.FilePath) && SupportedExtensions.Contains(Path.GetExtension(path))
                        && requested[track.Id].Any(t => string.Equals(NormalizePath(t.FilePath), path, StringComparison.OrdinalIgnoreCase)))
                        paths.Add(path);
                    else failures.Add(path);
                }
            }

            if (!RemoveTracksCore(removed, out var rollback)) return failures;
            try { await SaveCoreAsync(); }
            catch
            {
                rollback();
                throw;
            }

            // Release the current audio file before asking Windows to recycle it.
            CommitTrackRemoval(removed);
            foreach (var path in paths)
            {
                try
                {
                    FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                }
                catch (FileNotFoundException) { }
                catch (Exception) { failures.Add(path); }
            }
            return failures;
        }
        finally { _operationGate.Release(); }
    }

    public void AddRecent(Track track)
    {
        QueueMutation(() =>
        {
            if (!State.Tracks.Any(item => item.Id == track.Id))
            {
                return null;
            }

            var previousRecentTrackIds = State.RecentTrackIds.ToList();
            State.RecentTrackIds.Remove(track.Id);
            State.RecentTrackIds.Insert(0, track.Id);
            while (State.RecentTrackIds.Count > 50)
            {
                State.RecentTrackIds.RemoveAt(State.RecentTrackIds.Count - 1);
            }

            return () =>
            {
                State.RecentTrackIds.Clear();
                foreach (var id in previousRecentTrackIds)
                {
                    State.RecentTrackIds.Add(id);
                }
            };
        }, notifyLibraryChanged: false, notifyRecentChanged: true);
    }

    public IReadOnlyList<Track> GetRecentTracks()
    {
        var byId = State.Tracks
            .GroupBy(track => track.Id)
            .ToDictionary(group => group.Key, group => group.First());
        return State.RecentTrackIds
            .Where(byId.ContainsKey)
            .Select(id => byId[id])
            .ToList();
    }

    public async Task ClearLibraryAsync(CancellationToken cancellationToken = default)
    {
        using var shutdownLinked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdownCts.Token);
        cancellationToken = shutdownLinked.Token;
        await StopMaintenanceAsync();
        await _operationGate.WaitAsync(cancellationToken);
        try
        {
            EnsureLoaded();
            var previousTracks = State.Tracks.ToList();
            var previousPlaylists = State.Playlists.ToList();
            var previousFolders = State.Folders.ToList();
            var previousRecentTrackIds = State.RecentTrackIds.ToList();
            var previousArtistImages = State.ArtistImages.ToArray();
            State.Tracks.Clear();
            State.Playlists.Clear();
            State.Folders.Clear();
            State.RecentTrackIds.Clear();
            State.ArtistImages.Clear();
            try
            {
                await SaveCoreAsync(cancellationToken);
            }
            catch
            {
                foreach (var track in previousTracks)
                {
                    State.Tracks.Add(track);
                }

                foreach (var playlist in previousPlaylists)
                {
                    State.Playlists.Add(playlist);
                }

                foreach (var folder in previousFolders)
                {
                    State.Folders.Add(folder);
                }

                foreach (var id in previousRecentTrackIds)
                {
                    State.RecentTrackIds.Add(id);
                }

                State.ArtistImages.Clear();
                foreach (var artistImage in previousArtistImages)
                {
                    State.ArtistImages.Add(artistImage.Key, artistImage.Value);
                }

                throw;
            }

            App.Player.StopAndClear();
            AlbumArtCache.Clear(DataDirectory);
            ClearDirectory(Path.Combine(DataDirectory, "AlbumArt"));
            ClearDirectory(Path.Combine(DataDirectory, "Lyrics"));
            AlbumArtPathConverter.Clear();
            LibraryChanged?.Invoke(this, EventArgs.Empty);
            RecentChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    private static void ClearDirectory(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        foreach (var path in Directory.EnumerateFiles(directory))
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

    private static Task CollectFilesAsync(
        string folderPath,
        ICollection<string> files,
        CancellationToken cancellationToken,
        HashSet<string> visitedFolders,
        List<string> importErrors,
        int depth)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalizedPath;
        try
        {
            normalizedPath = NormalizePath(folderPath);
        }
        catch (Exception exception)
        {
            importErrors.Add(Loc.Format("Code_MusicLibraryService_PathError", folderPath, exception.Message));
            return Task.CompletedTask;
        }

        if (depth >= MaximumScanDepth)
        {
            importErrors.Add(Loc.Format("Code_MusicLibraryService_ScanDepthLimitReached", normalizedPath));
            return Task.CompletedTask;
        }

        if (!visitedFolders.Add(normalizedPath))
        {
            return Task.CompletedTask;
        }

        try
        {
            if ((File.GetAttributes(normalizedPath) & System.IO.FileAttributes.ReparsePoint) != 0)
            {
                importErrors.Add(Loc.Format("Code_MusicLibraryService_LinkFolderSkipped", normalizedPath));
                return Task.CompletedTask;
            }
        }
        catch (Exception exception)
        {
            importErrors.Add(Loc.Format("Code_MusicLibraryService_PathError", normalizedPath, exception.Message));
            return Task.CompletedTask;
        }

        string[] folderFiles;
        try
        {
            folderFiles = Directory.GetFiles(normalizedPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            importErrors.Add(Loc.Format("Code_MusicLibraryService_ReadFolderFailed", normalizedPath, exception.Message));
            folderFiles = Array.Empty<string>();
        }

        foreach (var file in folderFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (SupportedExtensions.Contains(Path.GetExtension(file)))
            {
                files.Add(file);
            }
        }

        string[] childFolders;
        try
        {
            childFolders = Directory.GetDirectories(normalizedPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            importErrors.Add(Loc.Format("Code_MusicLibraryService_EnumerateSubfoldersFailed", normalizedPath, exception.Message));
            return Task.CompletedTask;
        }

        foreach (var childFolder in childFolders)
        {
            CollectFilesAsync(childFolder, files, cancellationToken, visitedFolders, importErrors, depth + 1);
        }

        return Task.CompletedTask;
    }

    private static async Task CollectFilesAsync(
        StorageFolder folder,
        ICollection<StorageFile> files,
        CancellationToken cancellationToken,
        HashSet<string> visitedFolders,
        List<string> importErrors,
        int depth)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalizedPath;
        try
        {
            normalizedPath = NormalizePath(folder.Path);
        }
        catch (Exception exception)
        {
            importErrors.Add(Loc.Format("Code_MusicLibraryService_PathError", folder.Path, exception.Message));
            return;
        }

        if (depth >= MaximumScanDepth)
        {
            importErrors.Add(Loc.Format("Code_MusicLibraryService_ScanDepthLimitReached", normalizedPath));
            return;
        }

        if (!visitedFolders.Add(normalizedPath))
        {
            return;
        }

        try
        {
            if ((File.GetAttributes(normalizedPath) & System.IO.FileAttributes.ReparsePoint) != 0)
            {
                importErrors.Add(Loc.Format("Code_MusicLibraryService_LinkFolderSkipped", normalizedPath));
                return;
            }
        }
        catch (Exception exception)
        {
            importErrors.Add(Loc.Format("Code_MusicLibraryService_PathError", normalizedPath, exception.Message));
            return;
        }

        IReadOnlyList<StorageFile> folderFiles;
        try
        {
            folderFiles = await folder.GetFilesAsync().AsTask(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            importErrors.Add(Loc.Format("Code_MusicLibraryService_ReadFolderFailed", normalizedPath, exception.Message));
            folderFiles = Array.Empty<StorageFile>();
        }

        foreach (var file in folderFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (SupportedExtensions.Contains(file.FileType))
            {
                files.Add(file);
            }
        }

        IReadOnlyList<StorageFolder> childFolders;
        try
        {
            childFolders = await folder.GetFoldersAsync().AsTask(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            importErrors.Add(Loc.Format("Code_MusicLibraryService_EnumerateSubfoldersFailed", normalizedPath, exception.Message));
            return;
        }

        foreach (var childFolder in childFolders)
        {
            await CollectFilesAsync(childFolder, files, cancellationToken, visitedFolders, importErrors, depth + 1);
        }
    }

    private async Task<Track> ReadTrackAsync(StorageFile file, CancellationToken cancellationToken)
    {
        var properties = await file.Properties.GetMusicPropertiesAsync();
        var basicProperties = await file.GetBasicPropertiesAsync();
        var title = string.IsNullOrWhiteSpace(properties.Title)
            ? Path.GetFileNameWithoutExtension(file.Name)
            : properties.Title;
        var artist = string.IsNullOrWhiteSpace(properties.Artist) ? Loc.Get("Code_Common_UnknownArtist") : properties.Artist;
        var album = string.IsNullOrWhiteSpace(properties.Album) ? Loc.Get("Code_Common_UnknownAlbum") : properties.Album;

        var track = new Track
        {
            FilePath = file.Path,
            Title = title,
            Artist = artist,
            Album = album,
            Genre = properties.Genre is { Count: > 0 } ? string.Join("; ", properties.Genre) : string.Empty,
            Duration = properties.Duration,
            FileSize = (long)basicProperties.Size,
            DateAdded = DateTimeOffset.Now,
            LyricsPath = await ExtractEmbeddedLyricsAsync(file, cancellationToken)
        };
        track.AlbumArtPath = await ExtractAlbumArtAsync(file, cancellationToken, track);
        return track;
    }

    private async Task<Track> ReadTrackFromPathAsync(string filePath, CancellationToken cancellationToken)
    {
        var metadata = ShellAudioMetadataReader.TryRead(filePath);
        var tags = EmbeddedAudioTagsReader.Read(filePath);
        var title = string.IsNullOrWhiteSpace(metadata?.Title)
            ? Path.GetFileNameWithoutExtension(filePath)
            : metadata.Title.Trim();
        var artist = string.IsNullOrWhiteSpace(metadata?.Artist)
            ? Loc.Get("Code_Common_UnknownArtist")
            : metadata.Artist.Trim();
        var album = string.IsNullOrWhiteSpace(metadata?.Album)
            ? Loc.Get("Code_Common_UnknownAlbum")
            : metadata.Album.Trim();
        var albumArtPath = await StoreAlbumArtAsync(tags.AlbumArt, cancellationToken);
        if (albumArtPath is null)
        {
            albumArtPath = await StoreFolderArtworkAsync(filePath, cancellationToken);
        }

        return new Track
        {
            FilePath = filePath,
            Title = title,
            Artist = artist,
            Album = album,
            Genre = metadata?.Genre?.Trim() ?? string.Empty,
            Duration = metadata?.Duration ?? TimeSpan.Zero,
            FileSize = new FileInfo(filePath).Length,
            DateAdded = DateTimeOffset.Now,
            LyricsPath = await StoreLyricsTextAsync(tags.Lyrics, cancellationToken),
            AlbumArtPath = albumArtPath
        };
    }

    private async Task<string?> StoreFolderArtworkAsync(string filePath, CancellationToken cancellationToken)
    {
        var coverPath = FolderArtwork.Find(filePath);
        if (coverPath is null)
        {
            return null;
        }

        try
        {
            return await AlbumArtCache.EnsureAsync(coverPath, DataDirectory, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private async Task<string?> StoreLyricsTextAsync(string? lyrics, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(lyrics))
        {
            return null;
        }

        string? temporaryPath = null;
        try
        {
            var directory = Path.Combine(DataDirectory, "Lyrics");
            Directory.CreateDirectory(directory);
            var outputPath = Path.Combine(directory, $"{Guid.NewGuid():N}.lrc");
            temporaryPath = outputPath + $".{Guid.NewGuid():N}.tmp";
            await File.WriteAllTextAsync(temporaryPath, lyrics, cancellationToken);
            File.Move(temporaryPath, outputPath, overwrite: true);
            temporaryPath = null;
            return outputPath;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (temporaryPath is not null)
            {
                TryDeleteFile(temporaryPath);
            }
        }
    }

    private async Task<string?> StoreAlbumArtAsync(byte[]? image, CancellationToken cancellationToken)
    {
        if (image is null || image.Length == 0)
        {
            return null;
        }

        try
        {
            return await AlbumArtCache.StoreBytesAsync(image, DataDirectory, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private Task<string?> ExtractEmbeddedLyricsFromPathAsync(string filePath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return StoreLyricsTextAsync(EmbeddedAudioTagsReader.Read(filePath).Lyrics, cancellationToken);
    }

    private async Task<string?> ExtractAlbumArtFromPathAsync(string filePath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var image = EmbeddedAudioTagsReader.Read(filePath).AlbumArt;
        if (image is not null)
        {
            var stored = await StoreAlbumArtAsync(image, cancellationToken);
            if (stored is not null)
            {
                return stored;
            }
        }

        return await StoreFolderArtworkAsync(filePath, cancellationToken);
    }

    private static bool IsFolderAvailable(string path)
    {
        try
        {
            if (!Directory.Exists(path))
            {
                return false;
            }

            // Directory.Exists can succeed for a share whose contents are not
            // accessible. Force one enumeration to distinguish it from an empty,
            // available folder.
            using var enumerator = Directory.EnumerateFileSystemEntries(path).GetEnumerator();
            enumerator.MoveNext();
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (System.Security.SecurityException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }

    private static bool IsTrackMissing(string filePath, IReadOnlyList<(string Path, bool IsAvailable)> folders)
    {
        var containingFolders = folders.Where(folder => IsPathWithinFolder(filePath, folder.Path)).ToList();
        if (containingFolders.Any(folder => !folder.IsAvailable))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        try
        {
            File.GetAttributes(filePath);
            return false;
        }
        catch (FileNotFoundException)
        {
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            // The containing directory (or one of its ancestors) no longer
            // exists. An unplugged drive or offline share is not proof that
            // the track was deleted, so only report missing when a managed
            // root that contains the track was confirmed available and the
            // track's own directory is really gone.
            if (containingFolders.Count == 0 || !containingFolders.Any(folder => folder.IsAvailable))
            {
                return false;
            }

            var parent = Path.GetDirectoryName(filePath);
            return !string.IsNullOrEmpty(parent) && !Directory.Exists(parent);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (System.Security.SecurityException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }

    private static bool IsPathWithinFolder(string path, string folder)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(folder))
            {
                return false;
            }

            var fullPath = Path.GetFullPath(path);
            var fullFolder = Path.GetFullPath(folder);
            var folderPrefix = fullFolder.EndsWith(Path.DirectorySeparatorChar) || fullFolder.EndsWith(Path.AltDirectorySeparatorChar)
                ? fullFolder
                : fullFolder + Path.DirectorySeparatorChar;
            return fullPath.Equals(fullFolder, StringComparison.OrdinalIgnoreCase) ||
                   fullPath.StartsWith(folderPrefix, StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static string NormalizePath(string path) => Path.GetFullPath(path);
}
