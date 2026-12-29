using System.IO.Compression;
using System.Text.RegularExpressions;
using HydrogenPlayer.Helpers;
using HydrogenPlayer.Plugins.Abstractions;

namespace HydrogenPlayer.Plugins;

internal sealed record ExtensionPackage(string FilePath, PluginManifest Manifest)
{
    private const long MaxBytes = 64L * 1024 * 1024;

    public static ExtensionPackage Inspect(string file)
    {
        using var archive = ZipFile.OpenRead(file);
        return new(file, Validate(archive));
    }

    public void ExtractTo(string directory)
    {
        using var archive = ZipFile.OpenRead(FilePath);
        var actual = Validate(archive);
        if (actual.Id != Manifest.Id || actual.Version != Manifest.Version)
            throw new InvalidDataException(Loc.Get("Ext_InvalidPackage"));
        foreach (var entry in archive.Entries)
        {
            if (entry.Name.Length == 0) continue;
            var fullPath = Path.GetFullPath(entry.FullName, directory);
            if (!fullPath.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(Loc.Get("Ext_InvalidPackage"));
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            entry.ExtractToFile(fullPath, overwrite: false);
        }
    }

    private static PluginManifest Validate(ZipArchive zip)
    {
        var manifest = zip.GetEntry("plugin.json");
        if (manifest == null || manifest.Length > 65536 || zip.Entries.Count > 256)
            throw new InvalidDataException(Loc.Get("Ext_InvalidPackage"));
        long remaining = MaxBytes;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
        {
            var parts = entry.FullName.TrimEnd('/').Split('/');
            if (entry.Length > remaining || entry.FullName.Length > 220 ||
                parts.Any(p => p.Length == 0 || p.EndsWith('.') || p.EndsWith(' ') ||
                    p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || IsDevice(p)) ||
                !names.Add(entry.FullName))
                throw new InvalidDataException(Loc.Get("Ext_InvalidPackage"));
            remaining -= entry.Length;
        }
        using var reader = new StreamReader(manifest.Open());
        var info = PluginManifestStore.ParseManifest(reader.ReadToEnd());
        if (!Regex.IsMatch(info.Id, @"\A[A-Za-z0-9][A-Za-z0-9._-]{0,95}\z") ||
            info.Id.EndsWith('.') || IsDevice(info.Id) ||
            !info.Assembly.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
            !names.Contains(info.Assembly.Replace('\\', '/')))
            throw new InvalidDataException(Loc.Get("Ext_InvalidPackage"));
        return info;
    }

    private static bool IsDevice(string name) =>
        Regex.IsMatch(name, @"^(con|prn|aux|nul|com[0-9]|lpt[0-9])(\.|$)", RegexOptions.IgnoreCase);
}

public sealed partial class PluginManager
{
    internal event EventHandler? AppearanceChanged;
    internal IEnumerable<PluginManifest> Installed => _manifests.Values;
    internal LoadedPlugin? Active(string id) => _loadedPlugins.GetValueOrDefault(id);
    internal string DirectoryFor(string id) => _pluginDirectories[id];

    internal IEnumerable<ExtensionPackage> Catalog()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "Extensions");
        if (!Directory.Exists(root)) yield break;
        foreach (var path in Directory.EnumerateFiles(root, "*.hpplugin"))
        {
            ExtensionPackage package;
            try { package = ExtensionPackage.Inspect(path); }
            catch (Exception ex)
            {
                _hostLog.Error($"Invalid extension: {Path.GetFileName(path)}", ex);
                continue;
            }
            yield return package;
        }
    }

    internal async Task InstallAsync(ExtensionPackage package)
    {
        var id = package.Manifest.Id;
        var destination = Path.Combine(_pluginsDirectory, id);
        if (_manifests.ContainsKey(id) || Directory.Exists(destination) || File.Exists(destination))
            throw new IOException(Loc.Get("Ext_Duplicate"));

        // Stage outside discovery. The final directory becomes visible in one move.
        var temp = Path.Combine(_library.DataDirectory, ".install-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            await Task.Run(() => package.ExtractTo(temp));
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_manifests.ContainsKey(id)) throw new IOException(Loc.Get("Ext_Duplicate"));
            var manifest = PluginManifestStore.LoadManifest(Path.Combine(temp, "plugin.json"));
            // Even if a previous copy was enabled, never run a new package on install.
            _state.Enabled[id] = false;
            PluginManifestStore.SaveState(Path.Combine(_pluginsDirectory, "plugins.json"), _state);
            Directory.Move(temp, destination);
            _pluginDirectories[id] = destination;
            _manifests[id] = manifest;
            _errors.Remove(id);
            PluginsChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
        }
    }

    internal void Uninstall(string id)
    {
        if (!_pluginDirectories.TryGetValue(id, out var directory)) return;
        if (IsEnabled(id)) SetEnabled(id, false);
        if (IsEnabled(id)) throw new IOException(_errors.GetValueOrDefault(id));
        var archive = Path.Combine(_library.DataDirectory, "RemovedPlugins");
        Directory.CreateDirectory(archive);
        Directory.Move(directory, Path.Combine(archive, Path.GetFileName(directory) + "-" + Guid.NewGuid().ToString("N")));
        _pluginDirectories.Remove(id);
        _manifests.Remove(id);
        _errors.Remove(id);
        PluginsChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void ChangeSetting<T>(LoadedPlugin plugin, string key, T value)
    {
        if (!ReferenceEquals(Active(plugin.Manifest.Id), plugin)) return;
        plugin.Context.Settings.Set(key, value);
        if (plugin.Instance is IPluginPreferences preferences) preferences.SettingsChanged();
        if (plugin.Instance is IBackdropProvider) AppearanceChanged?.Invoke(this, EventArgs.Empty);
    }

    internal Backdrop? CurrentBackdrop()
    {
        foreach (var item in _loadedPlugins.Values.Reverse())
        {
            if (item.Instance is not IBackdropProvider provider) continue;
            try
            {
                var layer = provider.GetBackdrop(_playback.CurrentTrack?.AlbumArtPath);
                if (layer != null && double.IsFinite(layer.Opacity) && File.Exists(layer.Path)) return layer;
            }
            catch (Exception e) { item.Context.Log.Error("Background provider failed", e); }
        }
        return null;
    }
}
