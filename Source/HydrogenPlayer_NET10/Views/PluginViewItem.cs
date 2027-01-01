using HydrogenPlayer.Plugins;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace HydrogenPlayer.Views;

public sealed class PluginViewItem
{
    internal PluginViewItem(PluginManifest manifest, ExtensionPackage? package, PluginInfo? installed, bool chinese)
    {
        Manifest = manifest;
        Package = package;
        Installed = installed;
        Name = chinese ? manifest.NameZh ?? manifest.Name : manifest.Name;
        Description = chinese ? manifest.DescriptionZh ?? manifest.Description : manifest.Description;
        Element = PluginChemistry.ForCategory(manifest.Category);
        var (category, glyph, color) = Element switch
        {
            Elements.Oxygen => ("Ext_Appearance", Helpers.AppIcons.PaintBrush, Color.FromArgb(255, 107, 81, 188)),
            Elements.Carbon => ("Ext_Insights", Helpers.AppIcons.DataBarVertical, Color.FromArgb(255, 10, 124, 123)),
            _ => ("Ext_Tools", Helpers.AppIcons.Toolbox, Color.FromArgb(255, 54, 99, 189))
        };
        Category = Helpers.Loc.Get(category);
        Glyph = glyph;
        Tile = new SolidColorBrush(color);
        var state = installed switch
        {
            null => "Ext_Available",
            { Error: not null } => "Ext_Error",
            { IsLoaded: true } => "Ext_Active",
            _ => "Ext_Inactive"
        };
        Subtitle = Category + "  ·  " + Helpers.Loc.Get(Element switch
        {
            Elements.Oxygen => "Lab_Oxygen",
            Elements.Carbon => "Lab_Carbon",
            _ => "Lab_Nitrogen"
        }) + "  ·  " + Helpers.Loc.Get(state);
    }

    internal Elements Element { get; }
    internal PluginManifest Manifest { get; }
    internal PluginInfo? Installed { get; }
    internal ExtensionPackage? Package { get; }
    internal bool IsEnabled => Installed?.IsEnabled == true;
    public string Name { get; }
    public string Description { get; }
    public string Category { get; }
    public string Glyph { get; }
    public SolidColorBrush Tile { get; }
    public string Subtitle { get; }
}
