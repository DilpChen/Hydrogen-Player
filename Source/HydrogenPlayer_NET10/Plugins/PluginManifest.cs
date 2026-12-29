using System.Text.Json;
using System.Text.Json.Serialization;

namespace HydrogenPlayer.Plugins;

internal sealed class PluginManifest
{
    public int SchemaVersion { get; set; } = 1;
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string? Preview { get; set; }
    public string? NameZh { get; set; }
    public string? DescriptionZh { get; set; }
    public string Category { get; set; } = "tools";
    public string Assembly { get; set; } = string.Empty;
    public string? Type { get; set; }
    public string ApiVersion { get; set; } = "1.0";
    public string[] Platforms { get; set; } = ["win-x64"];
}

internal sealed class PluginHostState
{
    public Dictionary<string, bool> Enabled { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

internal static class PluginManifestStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public static PluginManifest LoadManifest(string path) => ParseManifest(File.ReadAllText(path));

    public static PluginManifest ParseManifest(string json)
    {
        var manifest = JsonSerializer.Deserialize<PluginManifest>(json, Options)
            ?? throw new InvalidDataException("Plugin manifest is empty.");
        if (string.IsNullOrWhiteSpace(manifest.Id))
            throw new InvalidDataException("Plugin manifest is missing id.");
        if (manifest.SchemaVersion != 1)
            throw new InvalidDataException($"Unsupported plugin schema version: {manifest.SchemaVersion}.");
        if (manifest.ApiVersion is not ("1.0" or "1.1"))
            throw new InvalidDataException($"Unsupported plugin API version: {manifest.ApiVersion}.");
        if (manifest.Platforms is null || !manifest.Platforms.Contains("win-x64", StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException("Plugin does not support the win-x64 platform.");
        if (string.IsNullOrWhiteSpace(manifest.Name))
            throw new InvalidDataException("Plugin manifest is missing name.");
        if (string.IsNullOrWhiteSpace(manifest.Version))
            throw new InvalidDataException("Plugin manifest is missing version.");
        if (string.IsNullOrWhiteSpace(manifest.Assembly))
            throw new InvalidDataException("Plugin manifest is missing assembly.");
        manifest.Description ??= string.Empty;
        manifest.Author ??= string.Empty;
        return manifest;
    }

    public static PluginHostState LoadState(string path)
    {
        if (!File.Exists(path))
            return new PluginHostState();
        try
        {
            var state = JsonSerializer.Deserialize<PluginHostState>(File.ReadAllText(path), Options) ?? new();
            state.Enabled = new(state.Enabled ?? new(), StringComparer.OrdinalIgnoreCase);
            return state;
        }
        catch (JsonException)
        {
            try
            {
                var backup = path + ".corrupt-" + DateTimeOffset.Now.ToString("yyyyMMddHHmmss");
                File.Move(path, backup, true);
            }
            catch
            {
            }
            return new PluginHostState();
        }
    }

    public static void SaveState(string path, PluginHostState state)
    {
        var json = JsonSerializer.Serialize(state, Options);
        AtomicFile.WriteAllText(path, json);
    }
}

internal static class AtomicFile
{
    public static void WriteAllText(string path, string contents)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, contents);
            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }
}
