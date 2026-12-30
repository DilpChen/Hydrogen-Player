namespace HydrogenPlayer.Plugins.Abstractions;

/// <summary>
/// Per-plugin JSON-backed settings stored under the plugin data directory.
/// </summary>
public interface IPluginSettings
{
    T Get<T>(string key, T defaultValue);
    void Set<T>(string key, T value);
}
