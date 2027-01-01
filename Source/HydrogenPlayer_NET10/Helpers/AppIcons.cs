using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace HydrogenPlayer.Helpers;

/// <summary>
/// Font and glyph definitions for the bundled Microsoft Fluent System Icons.
/// The OS font Segoe Fluent Icons only ships with Windows 11; keeping the
/// open-source font in the package makes every explicit FontIcon portable to
/// Windows 10 as well.
/// </summary>
internal static class AppIcons
{
    public const string Star = "\uF710";
    public const string StarFilled = "\uF719";
    public const string Play = "\uF610";
    public const string Pause = "\uF5AC";
    public const string Speaker = "\uEB43";
    public const string SpeakerMuted = "\uEB4B";
    public const string SignOut = "\uF6DA";
    public const string Checkmark = "\uF295";

    public const string PaintBrush = "\uF593";
    public const string DataBarVertical = "\uF340";
    public const string Toolbox = "\uF82F";

    internal static FontFamily RegularFont { get; } =
        new("ms-appx:///Assets/Fonts/FluentSystemIcons-Regular.ttf#FluentSystemIcons-Regular");

    internal static FontFamily FilledFont { get; } =
        new("ms-appx:///Assets/Fonts/FluentSystemIcons-Filled.ttf#FluentSystemIcons-Filled");

    internal static FontFamily FontFor(string glyph) =>
        glyph is StarFilled or Play or Pause ? FilledFont : RegularFont;

    internal static FontIcon Create(string glyph, double fontSize = 16) => new()
    {
        Glyph = glyph,
        FontFamily = FontFor(glyph),
        FontSize = fontSize
    };

    internal static void ApplyGlyph(FontIcon icon, string glyph)
    {
        icon.FontFamily = FontFor(glyph);
        icon.Glyph = glyph;
    }
}
