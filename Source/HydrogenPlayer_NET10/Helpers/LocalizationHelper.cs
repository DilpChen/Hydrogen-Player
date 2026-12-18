using System.Globalization;
// The WinRT loader requires package identity and fails in unpackaged WinUI apps.
// Use the Windows App SDK loader, which resolves this app's .pri resources.
using ResourceManager = Microsoft.Windows.ApplicationModel.Resources.ResourceManager;

namespace HydrogenPlayer.Helpers;

/// <summary>
/// Provides access to .resw resources for strings created in code-behind.
/// Keep user-visible text out of C# so en-US and zh-CN stay consistent.
/// </summary>
public static class Loc
{
    private static readonly object LoaderSync = new();
    private static ResourceManager? _resourceManager;

    public static string Get(string key)
    {
        try
        {
            ResourceManager resourceManager;
            lock (LoaderSync)
            {
                resourceManager = _resourceManager ??= new ResourceManager(
                    Path.Combine(AppContext.BaseDirectory, "HydrogenPlayer.pri"));
            }

            // .resw keys used by x:Uid contain dots, while PRI stores each
            // segment as a separate path level (for example A.B -> A/B).
            var value = resourceManager.MainResourceMap
                .GetValue("Resources/" + key.Replace('.', '/'))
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
