using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.UI.ViewManagement;

namespace HydrogenPlayer.Helpers;

internal static class Motion
{
    private static readonly UISettings Settings = new();
    internal static bool Enabled => Settings.AnimationsEnabled;

    // Animate from a temporary offset. The underlying visual always stays at
    // its final values, even if another interaction interrupts the transition.
    internal static Storyboard? Reveal(FrameworkElement target, double offset, int milliseconds)
    {
        if (!Enabled) return null;
        var transform = target.RenderTransform as TranslateTransform ?? new TranslateTransform();
        target.RenderTransform = transform;
        var storyboard = new Storyboard { FillBehavior = FillBehavior.Stop };
        void Add(string path, double from, double to)
        {
            var animation = new DoubleAnimation
            {
                From = from, To = to, Duration = TimeSpan.FromMilliseconds(milliseconds),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(animation, target);
            Storyboard.SetTargetProperty(animation, path);
            storyboard.Children.Add(animation);
        }
        Add("Opacity", 0.66, 1);
        Add("(UIElement.RenderTransform).(TranslateTransform.Y)", offset, 0);
        storyboard.Begin();
        return storyboard;
    }
}
