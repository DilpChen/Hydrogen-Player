using HydrogenPlayer.Plugins.Abstractions;

namespace HydrogenPlayer.Plugins;

internal sealed class PluginLogger : IPluginLogger
{
    private readonly object _sync = new();
    private readonly string _path;
    private readonly string _pluginId;

    public PluginLogger(string path, string pluginId)
    {
        _path = path;
        _pluginId = pluginId;
    }

    public void Info(string message) => Write("INFO", message, null);
    public void Warn(string message) => Write("WARN", message, null);
    public void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private void Write(string level, string message, Exception? exception)
    {
        try
        {
            lock (_sync)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                File.AppendAllText(_path,
                    $"{DateTimeOffset.Now:O} [{level}] {_pluginId}: {message}{Environment.NewLine}" +
                    (exception is null ? string.Empty : exception + Environment.NewLine));
            }
        }
        catch
        {
            // Logging must never crash the host.
        }
    }
}
