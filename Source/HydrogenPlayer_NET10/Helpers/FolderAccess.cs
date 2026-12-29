using System.Runtime.InteropServices.WindowsRuntime;
using System.Security.Cryptography;
using System.Text;
using Windows.Storage.AccessCache;
using Windows.Storage;

namespace HydrogenPlayer.Helpers;

internal static class FolderAccess
{
    public static string TokenForPath(string path)
    {
        var normalized = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized.ToUpperInvariant()));
        return "music-folder-" + Convert.ToHexString(hash);
    }

    public static bool TryRemember(StorageFolder folder)
    {
        try
        {
            StorageApplicationPermissions.FutureAccessList.AddOrReplace(TokenForPath(folder.Path), folder);
            return true;
        }
        catch
        {
            // An unpackaged app has no package identity, so FutureAccessList is
            // unavailable. Portable file access uses System.IO and the shell
            // property store instead, and does not require this token.
            return false;
        }
    }

    public static async Task<StorageFolder> GetFolderAsync(string path, CancellationToken cancellationToken)
    {
        var token = TokenForPath(path);
        if (StorageApplicationPermissions.FutureAccessList.ContainsItem(token))
        {
            try
            {
                return await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(token).AsTask(cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Fall through to the direct path. A stale or removed grant should
                // produce the normal actionable access error instead of hiding it.
            }
        }

        return await StorageFolder.GetFolderFromPathAsync(path).AsTask(cancellationToken);
    }
}
