namespace HydrogenPlayer.Plugins.Abstractions;

/// <summary>
/// Implement this interface in a plugin assembly. The host creates one instance
/// per enabled plugin and calls Initialize after the music library is ready.
/// </summary>
public interface IHydrogenPlayerPlugin
{
    void Initialize(IPluginContext context);
    void Dispose();
}
