using Microsoft.UI.Xaml.Data;

namespace HydrogenPlayer.Helpers;

public sealed class FavoriteGlyphConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, string language)
    {
        return value is true ? AppIcons.StarFilled : AppIcons.Star;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, string language)
    {
        throw new NotImplementedException();
    }
}
