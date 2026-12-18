using Microsoft.UI.Xaml.Data;

namespace HydrogenPlayer.Helpers;

/// <summary>
/// Provides localized favorite-button descriptions inside data templates.
/// A normal binding is used instead of x:Bind because WinUI data-template
/// bindings cannot cast a Track item to a DataTemplate binding root.
/// </summary>
public sealed class FavoriteDescriptionConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, string language)
    {
        if (string.Equals(parameter as string, "AutomationName", StringComparison.Ordinal))
        {
            return Loc.Get("Xaml_TrackListControl_FavoriteButton_AutomationName");
        }

        return value is true
            ? Loc.Get("Code_TrackListControl_RemoveFavoriteToolTip")
            : Loc.Get("Code_TrackListControl_AddFavoriteToolTip");
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, string language)
    {
        throw new NotImplementedException();
    }
}
