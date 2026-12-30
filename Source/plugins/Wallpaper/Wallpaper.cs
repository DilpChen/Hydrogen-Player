using HydrogenPlayer.Plugins.Abstractions;

namespace HydrogenPlayer.Plugins.Wallpaper;

[Plugin("hydrogen.wallpaper", "Backdrop", "1.1.0", Author = "Hydrogen Player")]
public sealed class Wallpaper : IHydrogenPlayerPlugin, IPluginPreferences, IBackdropProvider
{
    private IPluginContext _context = null!;
    public void Initialize(IPluginContext context) => _context = context;
    public void Dispose() { }
    public void SettingsChanged() { } // Read the latest settings on every backdrop request.

    public IReadOnlyList<PluginOption> GetOptions(bool chinese) =>
    [
        new PictureOption("Picture", chinese ? "背景图片" : "Background image"),
        new RangeOption("Opacity", chinese ? "图片不透明度 (%)" : "Image opacity (%)", 30, 5, 80),
        new RangeOption("Blur", chinese ? "图片模糊度 (%)" : "Image blur (%)", 0, 0, 100),
        new ToggleOption("FollowCover", chinese ? "播放时优先使用专辑封面" : "Prefer the current album cover", false)
    ];

    public Backdrop GetBackdrop(string? currentCoverPath)
    {
        var settings = _context.Settings;
        var image = Path.Combine(_context.PluginDirectory, Path.GetFileName(settings.Get("Picture", "")));
        if (settings.Get("FollowCover", false) && File.Exists(currentCoverPath))
            image = currentCoverPath;
        if (!File.Exists(image)) image = Path.Combine(_context.PluginDirectory, "dusk.png");
        return new Backdrop(image, Math.Clamp(settings.Get("Opacity", 30), 5, 80) / 100d)
        {
            Blur = Math.Clamp(settings.Get("Blur", 0), 0, 100)
        };
    }
}
