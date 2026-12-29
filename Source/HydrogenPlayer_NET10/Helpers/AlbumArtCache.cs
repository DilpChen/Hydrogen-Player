using System.Security.Cryptography;
using System.Text;
using Windows.Graphics.Imaging;
using Windows.Security.Cryptography;
using Windows.Storage;
using Windows.Storage.Streams;

namespace HydrogenPlayer.Helpers;

public static class AlbumArtCache
{
    private const int MaxDimension = 256;

    public static bool IsCachePath(string path, string dataDirectory)
    {
        try
        {
            var cacheDirectory = Path.TrimEndingDirectorySeparator(
                Path.GetFullPath(Path.Combine(dataDirectory, "AlbumArtCache"))) + Path.DirectorySeparatorChar;
            var fullPath = Path.GetFullPath(path);
            return fullPath.StartsWith(cacheDirectory, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or IOException)
        {
            return false;
        }
    }

    public static bool TryGetDisplayPath(string sourcePath, string dataDirectory, out string displayPath)
    {
        displayPath = sourcePath;
        if (File.Exists(sourcePath)) return true;
        if (IsCachePath(sourcePath, dataDirectory)) return false;

        displayPath = LegacyCachePath(sourcePath, dataDirectory);
        return File.Exists(displayPath);
    }

    // Older libraries sometimes store the original path instead of the cached copy.
    private static string LegacyCachePath(string sourcePath, string dataDirectory)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(sourcePath));
        return Path.Combine(dataDirectory, "AlbumArtCache",
            Convert.ToHexString(hash[..16]).ToLowerInvariant() + ".jpg");
    }

    public static int Cleanup(string dataDirectory, IEnumerable<string> retainedPaths)
    {
        var cacheDirectory = Path.Combine(dataDirectory, "AlbumArtCache");
        if (!Directory.Exists(cacheDirectory) ||
            File.GetAttributes(cacheDirectory).HasFlag(System.IO.FileAttributes.ReparsePoint)) return 0;
        var removed = 0;
        var retained = retainedPaths.Select(path => IsCachePath(path, dataDirectory)
                ? path : LegacyCachePath(path, dataDirectory))
            .Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.EnumerateFiles(cacheDirectory))
        {
            if (Path.GetExtension(path).Equals(".jpg", StringComparison.OrdinalIgnoreCase) &&
                Path.GetFileNameWithoutExtension(path) is { Length: 32 or 64 } stem &&
                stem.All(Uri.IsHexDigit) && !retained.Contains(Path.GetFullPath(path)))
            {
                if (TryDelete(path)) removed++;
            }
        }
        return removed;
    }

    public static void Clear(string dataDirectory)
    {
        var cacheDirectory = Path.Combine(dataDirectory, "AlbumArtCache");
        if (!Directory.Exists(cacheDirectory))
        {
            return;
        }

        foreach (var path in Directory.EnumerateFiles(cacheDirectory))
        {
            TryDelete(path);
        }
    }

    public static async Task<bool> IsSquareImageAsync(string imagePath, CancellationToken cancellationToken)
    {
        try
        {
            // Unpackaged apps cannot use StorageFile for arbitrary paths, so
            // read the bytes via System.IO and decode from memory instead.
            var bytes = await File.ReadAllBytesAsync(imagePath, cancellationToken);
            using var input = new InMemoryRandomAccessStream();
            await input.WriteAsync(CryptographicBuffer.CreateFromByteArray(bytes)).AsTask(cancellationToken);
            input.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(input).AsTask(cancellationToken);
            return decoder.PixelWidth == decoder.PixelHeight;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }

    public static void Delete(string path)
    {
        if (File.Exists(path))
        {
            TryDelete(path);
        }
    }

    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (System.Security.SecurityException)
        {
        }
        return false;
    }

    public static async Task<string?> EnsureAsync(string sourcePath, string dataDirectory, CancellationToken cancellationToken)
    {
        if (!File.Exists(sourcePath)) return null;
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(sourcePath).AsTask(cancellationToken);
            using var input = await file.OpenAsync(FileAccessMode.Read).AsTask(cancellationToken);
            return await StoreAsync(input, dataDirectory, cancellationToken);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception)
        {
            // Unpackaged apps cannot use StorageFile for arbitrary paths. The
            // cache itself lives in app data, so decode a copy read via System.IO.
            try
            {
                var bytes = await File.ReadAllBytesAsync(sourcePath, cancellationToken);
                return await StoreBytesAsync(bytes, dataDirectory, cancellationToken);
            }
            catch (OperationCanceledException) { throw; }
            catch { return null; }
        }
    }

    public static async Task<string?> StoreBytesAsync(byte[] bytes, string dataDirectory, CancellationToken cancellationToken)
    {
        if (bytes.Length == 0)
        {
            return null;
        }

        try
        {
            using var input = new InMemoryRandomAccessStream();
            await input.WriteAsync(CryptographicBuffer.CreateFromByteArray(bytes)).AsTask(cancellationToken);
            input.Seek(0);
            return await StoreAsync(input, dataDirectory, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    public static async Task<string> StoreAsync(IRandomAccessStream input, string dataDirectory, CancellationToken cancellationToken)
    {
        var decoder = await BitmapDecoder.CreateAsync(input).AsTask(cancellationToken);
        var scale = Math.Min(1.0, (double)MaxDimension / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
        var width = Math.Max(1, (int)Math.Round(decoder.PixelWidth * scale));
        var height = Math.Max(1, (int)Math.Round(decoder.PixelHeight * scale));
        var transform = new BitmapTransform
        {
            ScaledWidth = (uint)width,
            ScaledHeight = (uint)height,
            InterpolationMode = BitmapInterpolationMode.Fant
        };
        var pixels = await decoder.GetPixelDataAsync(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Premultiplied,
            transform,
            ExifOrientationMode.IgnoreExifOrientation,
            ColorManagementMode.DoNotColorManage).AsTask(cancellationToken);

        // Hash the normalized image, not album tags or a temporary file name.
        // Identical artwork shares one immutable URI across all consumers.
        using var output = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, output).AsTask(cancellationToken);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
            (uint)width, (uint)height, 96, 96, pixels.DetachPixelData());
        await encoder.FlushAsync().AsTask(cancellationToken);
        output.Seek(0);
        using var stream = output.AsStreamForRead();
        var bytes = new byte[checked((int)output.Size)];
        await stream.ReadExactlyAsync(bytes, cancellationToken);
        var name = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() + ".jpg";
        var folder = Path.Combine(dataDirectory, "AlbumArtCache");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);
        if (File.Exists(path) && new FileInfo(path).Length == bytes.Length)
        {
            var existing = await File.ReadAllBytesAsync(path, cancellationToken);
            if (existing.AsSpan().SequenceEqual(bytes)) return path;
        }

        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temp, bytes, cancellationToken);
            File.Move(temp, path, overwrite: true);
            AlbumArtPathConverter.Invalidate(path);
            return path;
        }
        finally { TryDelete(temp); }
    }
}
