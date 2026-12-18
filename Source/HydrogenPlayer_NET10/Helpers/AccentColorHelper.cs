using System.Globalization;
using Windows.UI;

namespace HydrogenPlayer.Helpers;

public static class AccentColorHelper
{
    public static Color Parse(string? value, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length != 7 || value[0] != '#')
        {
            return fallback;
        }

        return byte.TryParse(value.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var red)
            && byte.TryParse(value.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var green)
            && byte.TryParse(value.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var blue)
            ? Color.FromArgb(255, red, green, blue)
            : fallback;
    }

    public static string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    public static Color Adjust(Color color, double amount)
    {
        return Color.FromArgb(
            color.A,
            AdjustChannel(color.R, amount),
            AdjustChannel(color.G, amount),
            AdjustChannel(color.B, amount));
    }

    public static Color GetUiAccent(Color accent, bool isDark) =>
        Adjust(accent, isDark ? 0.22 : -0.12);

    public static Color GetContrastingForeground(Color background)
    {
        static double Linear(byte channel)
        {
            var value = channel / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        var luminance = 0.2126 * Linear(background.R) +
                        0.7152 * Linear(background.G) +
                        0.0722 * Linear(background.B);
        return luminance > 0.179
            ? Color.FromArgb(255, 0, 0, 0)
            : Color.FromArgb(255, 255, 255, 255);
    }

    private static byte AdjustChannel(byte channel, double amount)
    {
        var adjusted = amount >= 0
            ? channel + (255 - channel) * amount
            : channel * (1 + amount);
        return (byte)Math.Clamp(adjusted, 0, 255);
    }
}
