using Microsoft.Win32;

namespace HydrogenPlayer.Services;

public static class DefaultPlayer
{
    private const string Name = "Hydrogen Player";
    private const string Id = "HydrogenPlayer.Audio";
    private const string Capabilities = @"Software\HydrogenPlayer\Capabilities";

    [System.Runtime.InteropServices.DllImport("shlwapi.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int AssocQueryStringW(uint flags, uint query, string association,
        string verb, System.Text.StringBuilder result, ref uint length);

    private static string GetExecutablePath()
    {
        // Environment.ProcessPath is dotnet.exe when launched as
        // "dotnet HydrogenPlayer.dll". Register that host's apphost instead.
        var executable = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "HydrogenPlayer.exe"));
        if (File.Exists(executable))
            return executable;

        // A direct apphost launch is also valid when BaseDirectory differs
        // (for example in a test host), but never register the dotnet host.
        var processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath))
        {
            if (string.Equals(Path.GetFileName(processPath), "HydrogenPlayer.exe", StringComparison.OrdinalIgnoreCase) &&
                File.Exists(processPath))
            {
                return Path.GetFullPath(processPath);
            }
        }

        throw new InvalidOperationException(
            $"Cannot register Hydrogen Player: {executable} was not found. " +
            "Publish the complete portable folder and launch HydrogenPlayer.exe instead of dotnet.exe.");
    }

    internal static bool IsDefault(string extension)
    {
        uint size = 1024;
        var result = new System.Text.StringBuilder((int)size);
        // ASSOCSTR_EXECUTABLE queries the effective handler, including user choices.
        if (AssocQueryStringW(0, 2, extension, "open", result, ref size) != 0)
            return false;

        try
        {
            return PathsEqual(result.ToString(), GetExecutablePath());
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public static void Register()
    {
        var exe = GetExecutablePath();
        using var type = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + Id);
        type.SetValue("", "Hydrogen Player Audio");
        using var icon = type.CreateSubKey("DefaultIcon");
        icon.SetValue("", $"\"{exe}\",0");
        using var command = type.CreateSubKey(@"shell\open\command");
        command.SetValue("", $"\"{exe}\" \"%1\"");
        using var app = Registry.CurrentUser.CreateSubKey(Capabilities);
        app.SetValue("ApplicationName", Name);
        app.SetValue("ApplicationDescription", "Hydrogen Player · Local music");
        using var formats = app.CreateSubKey("FileAssociations");
        foreach (var extension in MusicLibraryService.SupportedExtensions)
            formats.SetValue(extension, Id);
        using var registered = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications");
        registered.SetValue(Name, Capabilities);
    }

    public static void Unregister()
    {
        // Delete only this application's registration. Do not clear default
        // file associations, UserChoice, or entries belonging to other apps.
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\" + Id, throwOnMissingSubKey: false);
        Registry.CurrentUser.DeleteSubKeyTree(Capabilities, throwOnMissingSubKey: false);

        using var registered = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications", writable: true);
        if (registered?.GetValue(Name) is string value &&
            string.Equals(value, Capabilities, StringComparison.OrdinalIgnoreCase))
        {
            registered.DeleteValue(Name, throwOnMissingValue: false);
        }
    }

    private static bool PathsEqual(string left, string right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
            return false;

        static string Normalize(string path) =>
            Path.GetFullPath(path.Trim().Trim('"')).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        try
        {
            return string.Equals(Normalize(left), Normalize(right), StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
