using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.Json;
using System.Text.Json.Serialization;
using HydrogenPlayer.Helpers;
using HydrogenPlayer.Models;

namespace HydrogenPlayer.Services;

public sealed class CorruptLibraryException : Exception
{
    public CorruptLibraryException(string message, string? backupPath, Exception innerException)
        : base(message, innerException)
    {
        BackupPath = backupPath;
    }

    public string? BackupPath { get; }
}

public sealed class LibraryRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly SemaphoreSlim _saveLock = new(1, 1);
    private readonly string _dataDirectory;
    private readonly string _libraryPath;

    private readonly string? _portableRoot;
    private string? _recoveryBackup;
    private string? _savedSettings;
    private string SettingsBackup => Path.Combine(_dataDirectory, "settings.recovery.json");

    private void Relocate(LibraryState state)
    {
        if (_portableRoot == null) return;
        var old = state.PortableRoot;
        state.PortableRoot = _portableRoot;
        if (string.IsNullOrEmpty(old) || old == _portableRoot) return;
        var prefix = Path.TrimEndingDirectorySeparator(old) + Path.DirectorySeparatorChar;
        string MovePath(string path) => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(_portableRoot, path[prefix.Length..]) : path;

        for (int i = 0; i < state.Folders.Count; i++)
            state.Folders[i] = MovePath(state.Folders[i]);
        foreach (var track in state.Tracks.Concat(state.Playlists.SelectMany(p => p.Tracks)).Distinct())
        {
            track.FilePath = MovePath(track.FilePath);
            if (track.AlbumArtPath != null) track.AlbumArtPath = MovePath(track.AlbumArtPath);
            if (track.LyricsPath != null) track.LyricsPath = MovePath(track.LyricsPath);
        }
        foreach (var playlist in state.Playlists)
            if (playlist.CoverPath != null) playlist.CoverPath = MovePath(playlist.CoverPath);
        foreach (var artist in state.ArtistImages.Keys.ToArray())
            state.ArtistImages[artist] = MovePath(state.ArtistImages[artist]);
    }

    public LibraryRepository()
    {
        var overrideDirectory = Environment.GetEnvironmentVariable("HYDROGEN_PLAYER_DATA_DIR");
        _dataDirectory = string.IsNullOrWhiteSpace(overrideDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HydrogenPlayer")
            : overrideDirectory;
        if (string.IsNullOrWhiteSpace(overrideDirectory) && File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.flag")))
        {
            _portableRoot = AppContext.BaseDirectory;
            _dataDirectory = Path.Combine(_portableRoot, "Data");
        }
        _libraryPath = Path.Combine(_dataDirectory, "library.json");
    }

    public string DataDirectory => _dataDirectory;
    public string LibraryPath => _libraryPath;

    public string? ReadLanguageSync()
    {
        try
        {
            using var stream = File.OpenRead(_libraryPath);
            using var document = JsonDocument.Parse(stream);
            if (document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("Settings", out var settings) &&
                settings.ValueKind == JsonValueKind.Object &&
                settings.TryGetProperty("Language", out var language) &&
                language.ValueKind == JsonValueKind.String)
            {
                return language.GetString();
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                         System.Security.SecurityException or JsonException)
        {
            // Startup language is best-effort; normal library loading reports errors.
        }

        return null;
    }

    public async Task<LibraryState> LoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using var stream = File.OpenRead(_libraryPath);
            var state = await JsonSerializer.DeserializeAsync<LibraryState>(stream, SerializerOptions, cancellationToken);
            if (state is null)
            {
                throw new JsonException("The library file contains a null root.");
            }

            state.Normalize();
            Relocate(state);
            return state;
        }
        catch (FileNotFoundException)
        {
            return new LibraryState { PortableRoot = _portableRoot };
        }
        catch (DirectoryNotFoundException)
        {
            // Confirm that the data directory itself can be created. An inaccessible
            // directory must fail the load rather than look like a new library.
            Directory.CreateDirectory(_dataDirectory);
            return new LibraryState { PortableRoot = _portableRoot };
        }
        catch (JsonException exception)
        {
            var backupPath = _recoveryBackup = TryPreserveCorruptLibrary();
            var recoveryMessage = backupPath is null
                ? Loc.Format("Code_LibraryRepository_BackupFailed", _libraryPath)
                : Loc.Format("Code_LibraryRepository_BackupPreserved", backupPath);
            throw new CorruptLibraryException(
                Loc.Format("Code_LibraryRepository_LoadFailed", recoveryMessage),
                backupPath,
                exception);
        }
    }

    public async Task<LibraryState> ResetAsync(CancellationToken cancellationToken = default)
    {
        var backup = _recoveryBackup ?? throw new InvalidOperationException(Loc.Get("Code_RecoveryChanged"));
        var bytes = await File.ReadAllBytesAsync(backup, cancellationToken);
        var original = await File.ReadAllBytesAsync(_libraryPath, cancellationToken);
        if (!bytes.AsSpan().SequenceEqual(original))
            throw new IOException(Loc.Get("Code_RecoveryChanged"));

        var state = RecoverSections(bytes);
        state.Normalize();
        Relocate(state);
        await SaveAsync(state, cancellationToken);
        _recoveryBackup = null;
        return state;
    }

    // Keep readable sections even if another section has the wrong type or enum.
    private LibraryState RecoverSections(byte[] bytes)
    {
        JsonObject? root = null;
        try
        {
            root = JsonNode.Parse(bytes, new JsonNodeOptions { PropertyNameCaseInsensitive = true },
                new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) as JsonObject;
        }
        catch (JsonException) { }

        var state = new LibraryState();
        try
        {
            if (File.Exists(SettingsBackup))
                state.Settings = JsonSerializer.Deserialize<PlayerSettings>(File.ReadAllBytes(SettingsBackup), SerializerOptions) ?? new();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }
        if (root == null) return state;

        T Read<T>(string name, T fallback)
        {
            try { return root[name] is { } node ? node.Deserialize<T>(SerializerOptions) ?? fallback : fallback; }
            catch (JsonException) { return fallback; }
        }

        state.PortableRoot = Read("PortableRoot", state.PortableRoot);
        state.Folders = Read("Folders", state.Folders);
        state.ArtistImages = Read("ArtistImages", state.ArtistImages);
        state.RecentTrackIds = Read("RecentTrackIds", state.RecentTrackIds);
        void RestoreItems<T>(string key, ICollection<T> items) where T : class
        {
            if (root[key] is not JsonArray array) return;
            foreach (var node in array)
            {
                try { if (node?.Deserialize<T>(SerializerOptions) is T item) items.Add(item); }
                catch (JsonException) { }
            }
        }
        RestoreItems("Tracks", state.Tracks);
        RestoreItems("Playlists", state.Playlists);
        if (root["Settings"] is JsonObject settings)
        {
            var valid = JsonSerializer.SerializeToNode(state.Settings, SerializerOptions)!.AsObject();
            foreach (var field in typeof(PlayerSettings).GetProperties())
            {
                if (settings[field.Name] is not { } value) continue;
                try
                {
                    _ = value.Deserialize(field.PropertyType, SerializerOptions);
                    valid[field.Name] = value.DeepClone();
                }
                catch (JsonException) { }
            }
            state.Settings = valid.Deserialize<PlayerSettings>(SerializerOptions)!;
        }
        return state;
    }

    public async Task SaveAsync(LibraryState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        state.Normalize();

        await _saveLock.WaitAsync(cancellationToken);
        try
        {
            // JsonElement is detached from the live collections. Capture it while
            // holding the lock so a later save cannot be overwritten by an older snapshot.
            var snapshot = JsonSerializer.SerializeToElement(state, SerializerOptions);
            Directory.CreateDirectory(_dataDirectory);
            var temporaryPath = _libraryPath + ".tmp";
            try
            {
                await using (var stream = File.Create(temporaryPath))
                {
                    await JsonSerializer.SerializeAsync(stream, snapshot, SerializerOptions, cancellationToken);
                }

                File.Move(temporaryPath, _libraryPath, true);
                // A truncated library may no longer contain its trailing Settings object.
                var settings = snapshot.GetProperty("Settings").GetRawText();
                if (_savedSettings != settings)
                {
                    try
                    {
                        await File.WriteAllTextAsync(SettingsBackup + ".tmp", settings);
                        File.Move(SettingsBackup + ".tmp", SettingsBackup, true);
                        _savedSettings = settings;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        TryDeleteTemporaryFile(SettingsBackup + ".tmp");
                    }
                }
            }
            catch
            {
                TryDeleteTemporaryFile(temporaryPath);
                throw;
            }
        }
        finally
        {
            _saveLock.Release();
        }
    }

    private string? TryPreserveCorruptLibrary()
    {
        try
        {
            using var source = File.OpenRead(_libraryPath);
            var digest = SHA256.HashData(source);
            var backupPath = _libraryPath + ".corrupt-" + Convert.ToHexString(digest);
            if (File.Exists(backupPath))
            {
                using var existing = File.OpenRead(backupPath);
                if (digest.AsSpan().SequenceEqual(SHA256.HashData(existing))) return backupPath;
                backupPath += "-" + Guid.NewGuid().ToString("N");
            }
            File.Copy(_libraryPath, backupPath, overwrite: false);
            return backupPath;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
        catch (System.Security.SecurityException)
        {
            return null;
        }
    }

    private static void TryDeleteTemporaryFile(string path)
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
    }
}
