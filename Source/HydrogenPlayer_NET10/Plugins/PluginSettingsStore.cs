using System.Text.Json;
using HydrogenPlayer.Plugins.Abstractions;

namespace HydrogenPlayer.Plugins;

internal sealed class PluginSettingsStore : IPluginSettings
{
    private readonly object _sync = new();
    private readonly string _path;
    private Dictionary<string, JsonElement> _values = new(StringComparer.OrdinalIgnoreCase);

    public PluginSettingsStore(string path)
    {
        _path = path;
        Load();
    }

    public T Get<T>(string key, T defaultValue)
    {
        lock (_sync)
        {
            if (!_values.TryGetValue(key, out var value))
                return defaultValue;
            try
            {
                return value.Deserialize<T>() ?? defaultValue!;
            }
            catch (JsonException)
            {
                return defaultValue;
            }
        }
    }

    public void Set<T>(string key, T value)
    {
        lock (_sync)
        {
            var next = new Dictionary<string, JsonElement>(_values, StringComparer.OrdinalIgnoreCase)
            {
                [key] = JsonSerializer.SerializeToElement(value)
            };
            var json = JsonSerializer.Serialize(next, new JsonSerializerOptions { WriteIndented = true });
            AtomicFile.WriteAllText(_path, json);
            _values = next;
        }
    }

    private void Load()
    {
        if (!File.Exists(_path))
            return;
        try
        {
            _values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(_path))
                ?? new(StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            _values = new(StringComparer.OrdinalIgnoreCase);
        }
    }
}
