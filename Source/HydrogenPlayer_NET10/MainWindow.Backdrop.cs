using HydrogenPlayer.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;

namespace HydrogenPlayer;

public sealed partial class MainWindow
{
    private long _backgroundRequest;
    private string? _backgroundPath;

    private async void UpdateExtensionBackdrop(object? sender, EventArgs args)
    {
        var request = ++_backgroundRequest;
        var layer = App.Plugins.CurrentBackdrop();
        if (layer == null)
        {
            ExtensionBackdrop.Source = null;
            _backgroundPath = null;
            return;
        }

        try
        {
            if (_backgroundPath != layer.Path)
            {
                var next = await ReadBackdropAsync(layer.Path);
                if (request != _backgroundRequest) return;
                ExtensionBackdrop.Source = next;
                _backgroundPath = layer.Path;
            }
            ExtensionBackdrop.Opacity = Math.Clamp(layer.Opacity, 0, .8);
        }
        catch (Exception ex)
        {
            if (request != _backgroundRequest) return;
            ExtensionBackdrop.Source = null;
            _backgroundPath = null;
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }

    internal static async Task<ImageSource> ReadBackdropAsync(string path)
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
        stream.Seek(0);
        var image = new BitmapImage();
        if (decoder.PixelWidth >= decoder.PixelHeight && decoder.PixelWidth > 1920) image.DecodePixelWidth = 1920;
        else if (decoder.PixelHeight > 1920) image.DecodePixelHeight = 1920;
        await image.SetSourceAsync(stream);
        return image;
    }
}
