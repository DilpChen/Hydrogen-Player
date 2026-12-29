namespace HydrogenPlayer.Plugins;

// Every plugin category contributes one element, regardless of how many
// plugins of that kind are active. Hydrogen is always supplied by the host.
[Flags]
internal enum Elements { None = 0, Oxygen = 1, Carbon = 2, Nitrogen = 4 }

internal static class PluginChemistry
{
    internal static Elements ForCategory(string? category) => category switch
    {
        "appearance" => Elements.Oxygen,
        "insights" => Elements.Carbon,
        _ => Elements.Nitrogen
    };

    internal static readonly Elements[] Combinations =
    [
        Elements.None, Elements.Oxygen, Elements.Carbon, Elements.Nitrogen,
        Elements.Oxygen | Elements.Carbon, Elements.Oxygen | Elements.Nitrogen,
        Elements.Carbon | Elements.Nitrogen, Elements.Oxygen | Elements.Carbon | Elements.Nitrogen
    ];

    // Curated identities, not a chemical equation or a count of installed plugins.
    internal static string Formula(this Elements elements) => elements switch
    {
        Elements.None => "H",
        Elements.Oxygen => "H₂O",
        Elements.Carbon => "CH₄",
        Elements.Nitrogen => "NH₃",
        Elements.Oxygen | Elements.Carbon => "CH₃OH",
        Elements.Oxygen | Elements.Nitrogen => "NH₂OH",
        Elements.Carbon | Elements.Nitrogen => "CH₃NH₂",
        Elements.Oxygen | Elements.Carbon | Elements.Nitrogen => "C₂H₅NO₂",
        _ => throw new ArgumentOutOfRangeException(nameof(elements))
    };
}

public sealed partial class PluginManager
{
    internal Elements ActiveElements(string? exceptId = null)
    {
        var current = Elements.None;
        foreach (var plugin in _loadedPlugins.Values)
            if (!string.Equals(plugin.Manifest.Id, exceptId, StringComparison.OrdinalIgnoreCase))
                current |= PluginChemistry.ForCategory(plugin.Manifest.Category);
        return current;
    }
}
