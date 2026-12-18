using System.Globalization;
using PackageResourceLoader = Microsoft.Windows.ApplicationModel.Resources.ResourceLoader;
using ResourceManager = Microsoft.Windows.ApplicationModel.Resources.ResourceManager;

namespace HydrogenPlayer.Helpers;

/// <summary>
/// Provides access to .resw resources for strings created in code-behind.
/// Keep user-visible text out of C# so en-US and zh-CN stay consistent.
/// </summary>
public static class Loc
{
    private static readonly object LoaderSync = new();
    private static ResourceManager? _fileResourceManager;
    private static PackageResourceLoader? _packageResourceLoader;
    private static bool? _isPackaged;

    private static bool IsPackaged
    {
        get
        {
            if (_isPackaged.HasValue)
            {
                return _isPackaged.Value;
            }

            try
            {
                _ = Windows.ApplicationModel.Package.Current;
                _isPackaged = true;
            }
            catch
            {
                _isPackaged = false;
            }

            return _isPackaged.Value;
        }
    }

    public static string Get(string key)
    {
        try
        {
            // .resw keys used by x:Uid contain dots, while PRI stores each
            // segment as a separate path level (for example A.B -> A/B).
            var resourcePath = key.Replace('.', '/');

            if (IsPackaged)
            {
                PackageResourceLoader loader;
                lock (LoaderSync)
                {
                    loader = _packageResourceLoader ??= new PackageResourceLoader();
                }

                var packageValue = loader.GetString(resourcePath);
                return string.IsNullOrEmpty(packageValue) ? key : packageValue;
            }

            ResourceManager resourceManager;
            lock (LoaderSync)
            {
                resourceManager = _fileResourceManager ??= new ResourceManager(
                    Path.Combine(AppContext.BaseDirectory, "HydrogenPlayer.pri"));
            }

            var value = resourceManager.MainResourceMap
                .GetValue("Resources/" + resourcePath)
                .ValueAsString;
            return string.IsNullOrEmpty(value) ? key : value;
        }
        catch
        {
            return key;
        }
    }

    public static string Format(string key, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, Get(key), args);
}
