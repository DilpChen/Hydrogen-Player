using System.ComponentModel;
using System.Reflection;
using HydrogenPlayer.Plugins.Abstractions;
using HydrogenPlayer.Services;

namespace HydrogenPlayer.Plugins;

public sealed record PluginInfo(
    string Id,
    string Name,
    string Version,
    string Author,
    string Description,
    bool IsEnabled,
    bool IsLoaded,
    string? Error);

internal sealed record LoadedPlugin(
    PluginManifest Manifest,
    PluginLoadContext LoadContext,
    IHydrogenPlayerPlugin Instance,
    PluginContext Context);

/// <summary>
/// Discovers, loads, enables, and disables plugins from the user data directory.
/// </summary>
public sealed partial class PluginManager : IDisposable
{
    private readonly MusicLibraryService _library;
    private readonly PlaybackService _playback;
    private readonly string _pluginsDirectory;
    private readonly Dictionary<string, PluginManifest> _manifests = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _pluginDirectories = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, LoadedPlugin> _loadedPlugins = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _errors = new(StringComparer.OrdinalIgnoreCase);
    private readonly PluginLogger _hostLog;
    private PluginHostState _state = new();
    private bool _initialized;
    private bool _disposed;

    public PluginManager(MusicLibraryService library, PlaybackService playback)
    {
        _library = library;
        _playback = playback;
        _pluginsDirectory = Path.Combine(library.DataDirectory, "Plugins");
        _hostLog = new PluginLogger(Path.Combine(_pluginsDirectory, "plugin-host.log"), "host");
    }

    public string PluginsDirectory => _pluginsDirectory;

    public IReadOnlyList<PluginInfo> Plugins => _manifests.Values
        .OrderBy(manifest => manifest.Name, StringComparer.OrdinalIgnoreCase)
        .Select(manifest => new PluginInfo(
            manifest.Id,
            manifest.Name,
            manifest.Version,
            manifest.Author,
            manifest.Description,
            IsEnabled(manifest.Id),
            _loadedPlugins.ContainsKey(manifest.Id),
            _errors.GetValueOrDefault(manifest.Id)))
        .ToArray();

    public event EventHandler? PluginsChanged;

    public void Initialize()
    {
        if (_initialized || _disposed)
            return;
        _initialized = true;

        try
        {
            Directory.CreateDirectory(_pluginsDirectory);
            _state = PluginManifestStore.LoadState(Path.Combine(_pluginsDirectory, "plugins.json"));
            _hostLog.Info("Plugin host initialized.");
        }
        catch (Exception exception)
        {
            _errors["__host__"] = exception.Message;
            _hostLog.Error("Plugin directory initialization failed.", exception);
            return;
        }

        _library.LibraryChanged += OnLibraryChanged;
        _playback.PropertyChanged += OnPlaybackPropertyChanged;
        _playback.PlaybackError += OnPlaybackError;
        try
        {
            ScanPlugins();
        }
        catch (Exception exception)
        {
            _errors["__host__"] = exception.Message;
            _hostLog.Error("Plugin discovery failed.", exception);
        }
    }

    public void Reload()
    {
        if (!_initialized || _disposed)
            return;
        UnloadAllPlugins();
        try
        {
            ScanPlugins();
        }
        catch (Exception exception)
        {
            _errors["__host__"] = exception.Message;
            _hostLog.Error("Plugin refresh failed.", exception);
            PluginsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void SetEnabled(string id, bool enabled)
    {
        if (_disposed)
            return;
        Initialize();
        if (!_manifests.TryGetValue(id, out var manifest))
            return;

        var previous = IsEnabled(id);
        _state.Enabled[id] = enabled;
        try
        {
            PluginManifestStore.SaveState(Path.Combine(_pluginsDirectory, "plugins.json"), _state);
        }
        catch (Exception exception)
        {
            _errors[id] = exception.Message;
            _state.Enabled[id] = previous;
            _hostLog.Error($"Could not save enabled state for {id}.", exception);
            PluginsChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (enabled)
        {
            try
            {
                LoadPlugin(manifest);
            }
            catch (Exception exception)
            {
                _errors[id] = exception.Message;
                _hostLog.Error($"Could not load plugin {id}.", exception);
            }
        }
        else
        {
            UnloadPlugin(id);
            _errors.Remove(id);
        }

        PluginsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _library.LibraryChanged -= OnLibraryChanged;
        _playback.PropertyChanged -= OnPlaybackPropertyChanged;
        _playback.PlaybackError -= OnPlaybackError;
        UnloadAllPlugins();
    }

    private bool IsEnabled(string id) =>
        _state.Enabled.TryGetValue(id, out var enabled) && enabled;

    private void ScanPlugins()
    {
        _manifests.Clear();
        _pluginDirectories.Clear();
        _errors.Clear();
        _hostLog.Info($"Scanning plugin directory: {_pluginsDirectory}");

        foreach (var directory in Directory.EnumerateDirectories(_pluginsDirectory).OrderBy(path => path))
        {
            var manifestPath = Path.Combine(directory, "plugin.json");
            if (!File.Exists(manifestPath))
                continue;

            PluginManifest? manifest = null;
            try
            {
                manifest = PluginManifestStore.LoadManifest(manifestPath);
                if (_manifests.ContainsKey(manifest.Id))
                    throw new InvalidOperationException($"Duplicate plugin id: {manifest.Id}");
                _manifests.Add(manifest.Id, manifest);
                _pluginDirectories[manifest.Id] = directory;
                _hostLog.Info($"Discovered plugin {manifest.Id}; enabled={IsEnabled(manifest.Id)}.");
                if (IsEnabled(manifest.Id))
                    LoadPlugin(manifest);
            }
            catch (Exception exception)
            {
                var id = manifest?.Id ?? Path.GetFileName(directory);
                _errors[id] = exception.Message;
                _hostLog.Error($"Could not load plugin {id}.", exception);
            }
        }

        PluginsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void LoadPlugin(PluginManifest manifest)
    {
        if (_loadedPlugins.ContainsKey(manifest.Id) || _disposed)
            return;

        var pluginDirectory = _pluginDirectories[manifest.Id];
        var assemblyPath = Path.GetFullPath(Path.Combine(pluginDirectory, manifest.Assembly));
        var directoryPrefix = Path.GetFullPath(pluginDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!assemblyPath.StartsWith(directoryPrefix, StringComparison.OrdinalIgnoreCase) || !File.Exists(assemblyPath))
            throw new FileNotFoundException("Plugin assembly was not found inside its plugin directory.", assemblyPath);

        var loadContext = new PluginLoadContext(assemblyPath);
        _hostLog.Info($"Loading plugin {manifest.Id} from {assemblyPath}.");
        IHydrogenPlayerPlugin? instance = null;
        try
        {
            using var input = File.OpenRead(assemblyPath);
            var assembly = loadContext.LoadFromStream(input);
            var pluginType = FindPluginType(assembly, manifest);
            instance = Activator.CreateInstance(pluginType) as IHydrogenPlayerPlugin
                ?? throw new InvalidOperationException($"Plugin type {pluginType.FullName} does not implement IHydrogenPlayerPlugin.");

            var logger = new PluginLogger(Path.Combine(pluginDirectory, "plugin.log"), manifest.Id);
            var settings = new PluginSettingsStore(Path.Combine(pluginDirectory, "settings.json"));
            var context = new PluginContext(
                typeof(PluginManager).Assembly.GetName().Version?.ToString() ?? "0.0.0",
                _library.DataDirectory,
                pluginDirectory,
                _library,
                _playback,
                logger,
                settings);

            instance.Initialize(context);
            var initialPlayback = PluginSnapshots.CreatePlayback(_playback);
            context.RaiseTrackChanged(initialPlayback.CurrentTrack);
            context.RaiseLibraryChanged(new LibraryChangedEventArgs(_library.State.Tracks.Count, _library.State.Playlists.Count));
            context.RaisePlaybackStateChanged(initialPlayback);
            _loadedPlugins[manifest.Id] = new LoadedPlugin(manifest, loadContext, instance, context);
            _errors.Remove(manifest.Id);
            logger.Info($"Loaded {manifest.Name} {manifest.Version}.");
            _hostLog.Info($"Plugin {manifest.Id} loaded successfully.");
        }
        catch
        {
            try
            {
                instance?.Dispose();
            }
            catch
            {
            }
            loadContext.Unload();
            throw;
        }
    }

    private static Type FindPluginType(Assembly assembly, PluginManifest manifest)
    {
        Type[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            types = exception.Types.Where(type => type is not null).Cast<Type>().ToArray();
        }

        if (!string.IsNullOrWhiteSpace(manifest.Type))
        {
            var configuredType = assembly.GetType(manifest.Type.Trim(), throwOnError: false)
                ?? throw new InvalidOperationException($"Plugin type {manifest.Type} was not found.");
            if (!typeof(IHydrogenPlayerPlugin).IsAssignableFrom(configuredType) || configuredType.IsAbstract)
                throw new InvalidOperationException($"Plugin type {manifest.Type} is not a concrete IHydrogenPlayerPlugin.");
            return configuredType;
        }

        return types.FirstOrDefault(type =>
                   !type.IsAbstract &&
                   typeof(IHydrogenPlayerPlugin).IsAssignableFrom(type) &&
                   string.Equals(type.GetCustomAttribute<PluginAttribute>()?.Id, manifest.Id, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("No plugin implementation with a matching PluginAttribute was found.");
    }

    private void UnloadPlugin(string id)
    {
        if (!_loadedPlugins.Remove(id, out var loaded))
            return;
        try
        {
            loaded.Instance.Dispose();
        }
        catch (Exception exception)
        {
            loaded.Context.Log.Error("Plugin disposal failed.", exception);
        }
        loaded.LoadContext.Unload();
    }

    private void UnloadAllPlugins()
    {
        foreach (var id in _loadedPlugins.Keys.ToArray())
            UnloadPlugin(id);
    }

    private void OnLibraryChanged(object? sender, EventArgs e)
    {
        var args = new LibraryChangedEventArgs(_library.State.Tracks.Count, _library.State.Playlists.Count);
        foreach (var loaded in _loadedPlugins.Values)
            loaded.Context.RaiseLibraryChanged(args);
    }

    private void OnPlaybackPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(PlaybackService.CurrentTrack) or
                                   nameof(PlaybackService.IsPlaying) or
                                   nameof(PlaybackService.Volume) or
                                   nameof(PlaybackService.IsShuffleEnabled) or
                                   nameof(PlaybackService.RepeatMode)))
            return;

        var snapshot = PluginSnapshots.CreatePlayback(_playback);
        foreach (var loaded in _loadedPlugins.Values)
        {
            if (e.PropertyName == nameof(PlaybackService.CurrentTrack))
                loaded.Context.RaiseTrackChanged(snapshot.CurrentTrack);
            loaded.Context.RaisePlaybackStateChanged(snapshot);
        }
    }

    private void OnPlaybackError(object? sender, string message)
    {
        foreach (var loaded in _loadedPlugins.Values)
            loaded.Context.RaisePlaybackError(message);
    }
}
