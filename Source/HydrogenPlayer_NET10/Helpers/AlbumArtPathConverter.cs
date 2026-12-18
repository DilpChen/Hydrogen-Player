using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;

namespace HydrogenPlayer.Helpers;

public sealed class AlbumArtPathConverter : IValueConverter
{
    private const int DecodeSize = 256;
    private const int CacheLimit = 96;
    private static readonly object CacheLock = new();
    private static readonly Dictionary<string, BitmapImage> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static void Invalidate(string path)
    {
        lock (CacheLock)
        {
            Cache.Remove(path);
        }
    }

    public static void Clear()
    {
        lock (CacheLock)
        {
            Cache.Clear();
        }
    }

    public object? Convert(object? value, Type targetType, object? parameter, string language)
    {
        string displayPath;
        if (value is string appResource && appResource.StartsWith("ms-appx:///", StringComparison.OrdinalIgnoreCase))
        {
            displayPath = appResource;
        }
        else if (value is string path &&
                 AlbumArtCache.TryGetDisplayPath(path, App.Library.DataDirectory, out var cachedPath))
        {
            displayPath = cachedPath;
        }
        else
        {
            return null;
        }

        lock (CacheLock)
        {
            if (Cache.TryGetValue(displayPath, out var cached))
            {
                Cache.Remove(displayPath);
                Cache[displayPath] = cached;
                return cached;
            }

            var bitmap = new BitmapImage(new Uri(displayPath, UriKind.Absolute))
            {
                DecodePixelWidth = DecodeSize,
                DecodePixelHeight = DecodeSize
            };
            Cache[displayPath] = bitmap;
            if (Cache.Count > CacheLimit)
            {
                var oldest = Cache.Keys.FirstOrDefault();
                if (oldest is not null)
                {
                    Cache.Remove(oldest);
                }
            }

            return bitmap;
        }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, string language)
    {
        throw new NotImplementedException();
    }
}
