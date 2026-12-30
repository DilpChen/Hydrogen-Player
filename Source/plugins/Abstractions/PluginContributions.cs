namespace HydrogenPlayer.Plugins.Abstractions;

// Optional contributions. Version 1.0 plugins can still implement just IHydrogenPlayerPlugin.
public interface IBackdropProvider
{
    // Called on the UI thread after a track, setting or plugin change.
    Backdrop? GetBackdrop(string? currentCoverPath);
}

public sealed record Backdrop(string Path, double Opacity)
{
    // Optional raster-image blur strength from 0 (off) to 100 (strongest).
    // Keeping the two-argument constructor preserves binary compatibility with
    // backdrop plugins compiled against API 1.0/1.1.
    public double Blur { get; init; }
}

public interface IPluginPreferences
{
    IReadOnlyList<PluginOption> GetOptions(bool chinese);
    void SettingsChanged();
}

public abstract record PluginOption(string Key, string Label);
public sealed record ToggleOption(string Key, string Label, bool Default)
    : PluginOption(Key, Label);
public sealed record RangeOption(string Key, string Label, int Default, int Min, int Max, int Step = 1)
    : PluginOption(Key, Label);
public sealed record PictureOption(string Key, string Label) : PluginOption(Key, Label);

public interface IPluginSummary
{
    string GetSummary(bool chinese);
}
