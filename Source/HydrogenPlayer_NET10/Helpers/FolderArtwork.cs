namespace HydrogenPlayer.Helpers;

/// <summary>
/// Locates a common cover image stored next to an audio file. Only the audio
/// file's own directory is searched so that unrelated artwork from sibling
/// album directories is never picked up.
/// </summary>
internal static class FolderArtwork
{
    private static readonly string[] PreferredNames = { "cover", "folder", "front", "album", "albumart" };
    private static readonly string[] PreferredExtensions = { ".jpg", ".jpeg", ".png", ".webp", ".bmp" };

    public static string? Find(string audioFilePath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(audioFilePath))
            {
                return null;
            }

            var directory = Path.GetDirectoryName(audioFilePath);
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            {
                return null;
            }

            string? best = null;
            var bestRank = int.MaxValue;
            foreach (var file in Directory.EnumerateFiles(directory))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                var nameRank = -1;
                for (var index = 0; index < PreferredNames.Length; index++)
                {
                    if (string.Equals(PreferredNames[index], name, StringComparison.OrdinalIgnoreCase))
                    {
                        nameRank = index;
                        break;
                    }
                }

                if (nameRank < 0)
                {
                    continue;
                }

                var extension = Path.GetExtension(file);
                var extensionRank = -1;
                for (var index = 0; index < PreferredExtensions.Length; index++)
                {
                    if (string.Equals(PreferredExtensions[index], extension, StringComparison.OrdinalIgnoreCase))
                    {
                        extensionRank = index;
                        break;
                    }
                }

                if (extensionRank < 0)
                {
                    continue;
                }

                var rank = nameRank * 16 + extensionRank;
                if (rank < bestRank)
                {
                    bestRank = rank;
                    best = file;
                }
            }

            return best;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                              ArgumentException or NotSupportedException or
                                              System.Security.SecurityException)
        {
            return null;
        }
    }
}
