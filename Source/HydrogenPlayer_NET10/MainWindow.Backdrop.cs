using HydrogenPlayer.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.UI;

namespace HydrogenPlayer;

public sealed partial class MainWindow
{
    private long _backgroundRequest;
    private string? _backgroundKey;
    private bool _backdropActive;

    private async void UpdateExtensionBackdrop(object? sender, EventArgs args)
    {
        var request = ++_backgroundRequest;
        var layer = App.Plugins.CurrentBackdrop();
        if (layer == null)
        {
            ExtensionBackdrop.Source = null;
            _backgroundKey = null;
            ApplyBackdropChrome(false);
            return;
        }

        try
        {
            var blur = double.IsFinite(layer.Blur) ? Math.Round(Math.Clamp(layer.Blur, 0, 100)) : 0;
            var key = $"{layer.Path}|{blur}";
            if (_backgroundKey != key)
            {
                var next = await ReadBackdropAsync(layer.Path, blur);
                if (request != _backgroundRequest) return;
                ExtensionBackdrop.Source = next;
                _backgroundKey = key;
            }
            ExtensionBackdrop.Opacity = Math.Clamp(layer.Opacity, 0, .8);
            ApplyBackdropChrome(true);
        }
        catch (Exception ex)
        {
            if (request != _backgroundRequest) return;
            ExtensionBackdrop.Source = null;
            _backgroundKey = null;
            ApplyBackdropChrome(false);
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }

    /// <summary>
    /// Lets a backdrop provider paint behind the title bar, navigation pane,
    /// content, and playback bar instead of only behind the current page.
    /// </summary>
    private void ApplyBackdropChrome(bool active)
    {
        _backdropActive = active;
        var transparent = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
        var theme = RootGrid.ActualTheme == ElementTheme.Dark ? "Dark" : "Light";
        var palette = Application.Current.Resources.ThemeDictionaries[theme] as ResourceDictionary;
        var appBackground = palette?["AppBackgroundBrush"] as Brush ?? transparent;
        var paneBackground = palette?["PaneBackgroundBrush"] as Brush ?? appBackground;

        // Keep the existing opaque surfaces when no provider is active.
        // With a backdrop, one full-window layer supplies the base color and
        // the chrome surfaces become transparent so the image is continuous.
        WindowBackdropLayer.Background = active ? appBackground : transparent;
        AppTitleBar.Background = active ? transparent : paneBackground;
        Nav.Background = active ? transparent : appBackground;
        ContentSurface.Background = active ? transparent : appBackground;
        PlayerBarHost.Background = active ? transparent : paneBackground;
    }

    internal static async Task<ImageSource> ReadBackdropAsync(string path, double blur = 0)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (input.Length > 32L * 1024 * 1024) throw new InvalidDataException(Loc.Get("Ext_BadImage"));
        using var stream = input.AsRandomAccessStream();
        if (Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase))
        {
            var vector = new SvgImageSource { RasterizePixelWidth = 1800 };
            if (await vector.SetSourceAsync(stream) != SvgImageSourceLoadStatus.Success)
                throw new InvalidDataException(Loc.Get("Ext_BadImage"));
            return vector;
        }

        var decoder = await BitmapDecoder.CreateAsync(stream);
        if ((long)decoder.PixelWidth * decoder.PixelHeight > 80000000)
            throw new InvalidDataException(Loc.Get("Ext_BadImage"));

        var blurPercent = double.IsFinite(blur) ? (int)Math.Round(Math.Clamp(blur, 0, 100)) : 0;
        if (blurPercent > 0)
        {
            // Blur is inherently low-frequency; processing a slightly smaller
            // bitmap avoids doing large-radius work on every source pixel.
            var scale = Math.Min(1d, 1280d / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
            var width = Math.Max(1, (int)Math.Round(decoder.PixelWidth * scale));
            var height = Math.Max(1, (int)Math.Round(decoder.PixelHeight * scale));
            var transform = new BitmapTransform
            {
                ScaledWidth = (uint)width,
                ScaledHeight = (uint)height,
                InterpolationMode = BitmapInterpolationMode.Fant
            };
            var pixelData = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied,
                transform,
                ExifOrientationMode.IgnoreExifOrientation,
                ColorManagementMode.DoNotColorManage);
            var pixels = await Task.Run(() =>
                BackdropImageProcessor.BlurBgra(pixelData.DetachPixelData(), width, height, blurPercent));
            using var output = new InMemoryRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
            encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                (uint)width, (uint)height, 96, 96, pixels);
            await encoder.FlushAsync();
            output.Seek(0);
            var blurred = new BitmapImage();
            await blurred.SetSourceAsync(output);
            return blurred;
        }

        stream.Seek(0);
        var image = new BitmapImage();
        if (decoder.PixelWidth >= decoder.PixelHeight && decoder.PixelWidth > 1920) image.DecodePixelWidth = 1920;
        else if (decoder.PixelHeight > 1920) image.DecodePixelHeight = 1920;
        await image.SetSourceAsync(stream);
        return image;
    }
}
