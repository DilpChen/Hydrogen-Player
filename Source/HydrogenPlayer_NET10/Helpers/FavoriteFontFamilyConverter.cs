using Microsoft.UI.Xaml.Data;

namespace HydrogenPlayer.Helpers;

public sealed class FavoriteFontFamilyConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, string language) =>
        value is true ? AppIcons.FilledFont : AppIcons.RegularFont;

    public object ConvertBack(object? value, Type targetType, object? parameter, string language)
    {
        throw new NotImplementedException();
    }
}
