namespace HydrogenPlayer.Helpers;

internal static class BackdropImageProcessor
{
    /// <summary>
    /// Applies three separable box-blur passes to premultiplied BGRA pixels.
    /// Three close box blurs approximate a Gaussian while staying linear in
    /// pixel count, so dragging the blur slider remains responsive.
    /// </summary>
    internal static byte[] BlurBgra(byte[] pixels, int width, int height, int percent)
    {
        if (percent <= 0 || width <= 0 || height <= 0) return pixels;

        // A percentage mapped against the short edge keeps the same visual
        // strength for landscape photos, square covers, and small pictures.
        percent = Math.Clamp(percent, 1, 100);
        var maxRadius = Math.Max(2, (int)Math.Round(Math.Min(width, height) * 0.12));
        var radius = Math.Clamp((int)Math.Round(maxRadius * percent / 100d), 1, maxRadius);
        var window = radius * 2 + 1;
        var source = (byte[])pixels.Clone();
        var buffer = new byte[source.Length];

        for (var pass = 0; pass < 3; pass++)
        {
            BlurHorizontal(source, buffer, width, height, radius, window);
            BlurVertical(buffer, source, width, height, radius, window);
        }
        return source;
    }

    private static void BlurHorizontal(byte[] source, byte[] target, int width, int height, int radius, int window)
    {
        var stride = width * 4;
        Parallel.For(0, height, y =>
        {
            var row = y * stride;
            for (var channel = 0; channel < 4; channel++)
            {
                var sum = (radius + 1) * source[row + channel];
                for (var i = 1; i <= radius; i++)
                    sum += source[row + Math.Min(i, width - 1) * 4 + channel];

                for (var x = 0; x < width; x++)
                {
                    target[row + x * 4 + channel] = (byte)(sum / window);
                    var removeX = Math.Max(x - radius, 0);
                    var addX = Math.Min(x + radius + 1, width - 1);
                    sum += source[row + addX * 4 + channel] - source[row + removeX * 4 + channel];
                }
            }
        });
    }

    private static void BlurVertical(byte[] source, byte[] target, int width, int height, int radius, int window)
    {
        Parallel.For(0, width, x =>
        {
            for (var channel = 0; channel < 4; channel++)
            {
                var sum = (radius + 1) * source[x * 4 + channel];
                for (var i = 1; i <= radius; i++)
                    sum += source[(Math.Min(i, height - 1) * width + x) * 4 + channel];

                for (var y = 0; y < height; y++)
                {
                    target[(y * width + x) * 4 + channel] = (byte)(sum / window);
                    var removeY = Math.Max(y - radius, 0);
                    var addY = Math.Min(y + radius + 1, height - 1);
                    sum += source[(addY * width + x) * 4 + channel]
                        - source[(removeY * width + x) * 4 + channel];
                }
            }
        });
    }
}
