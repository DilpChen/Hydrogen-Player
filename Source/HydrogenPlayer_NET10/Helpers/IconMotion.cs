using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace HydrogenPlayer.Helpers;

internal static class IconMotion
{
    internal static void Attach(UIElement root)
    {
        // Listen once, including input handled by WinUI's own button templates.
        root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            if (e.GetCurrentPoint(root).Properties.IsLeftButtonPressed)
                Animate(e.OriginalSource as DependencyObject);
        }), true);
        root.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, e) =>
        {
            if (e.Key is VirtualKey.Space or VirtualKey.Enter && !e.KeyStatus.WasKeyDown)
                Animate(e.OriginalSource as DependencyObject);
        }), true);
    }

    private static void Animate(DependencyObject? source)
    {
        for (var node = source; node != null; node = VisualTreeHelper.GetParent(node))
        {
            switch (node)
            {
                case NavigationViewItem item:
                    if (item.IsEnabled && item.Tag is string tag) Bounce(item.Icon, tag);
                    return;
                case AppBarButton command:
                    if (command.IsEnabled) Bounce(command.Icon, command.Name);
                    return;
                case ButtonBase button:
                    if (button.IsEnabled && button.Content is IconElement icon)
                        Bounce(icon, button.Name);
                    return;
            }
        }
    }

    private static void Bounce(IconElement? icon, string action)
    {
        if (icon is null or AnimatedIcon || !Motion.Enabled || icon.ActualWidth <= 0 || icon.ActualHeight <= 0)
            return;

        var visual = ElementCompositionPreview.GetElementVisual(icon);
        var compositor = visual.Compositor;
        visual.CenterPoint = new Vector3((float)icon.ActualWidth / 2, (float)icon.ActualHeight / 2, 0);
        var duration = TimeSpan.FromMilliseconds(310);
        var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.2f, 0), new Vector2(0.25f, 1));
        var scale = compositor.CreateVector3KeyFrameAnimation();
        scale.Duration = duration;
        // An implicit first frame starts at the current pose on repeated clicks.
        scale.InsertKeyFrame(0.23f, new Vector3(0.88f, 0.80f, 1), ease);
        var pop = action is "favorites" or "FavoriteButton" or "search" ? 1.17f : 1.09f;
        scale.InsertKeyFrame(0.58f, new Vector3(pop, pop, 1), ease);
        scale.InsertKeyFrame(1, Vector3.One, ease);
        visual.StartAnimation("Scale", scale);

        var angle = action switch
        {
            "recent" or "ListeningTools" => -26f,
            "favorites" or "FavoriteButton" => 20f,
            "library" or "appearance" or "ShuffleButton" => -13f,
            "search" or "files" or "audio" => 12f,
            "RepeatButton" => 32f,
            _ => 0f
        };
        if (angle != 0)
        {
            var turn = compositor.CreateScalarKeyFrameAnimation();
            turn.Duration = duration;
            turn.InsertKeyFrame(0.32f, angle, ease);
            turn.InsertKeyFrame(0.65f, -angle * 0.24f, ease);
            turn.InsertKeyFrame(1, 0, ease);
            visual.StartAnimation("RotationAngleInDegrees", turn);
        }

        var delta = icon is SymbolIcon symbol ? symbol.Symbol switch
        {
            Symbol.Next or Symbol.Play => new Vector3(3, 0, 0),
            Symbol.Previous => new Vector3(-3, 0, 0),
            Symbol.Home or Symbol.List => new Vector3(0, -3, 0),
            _ => Vector3.Zero
        } : Vector3.Zero;
        if (delta == Vector3.Zero) return;
        var move = compositor.CreateVector3KeyFrameAnimation();
        move.Duration = duration;
        move.InsertKeyFrame(0.48f, delta, ease);
        move.InsertKeyFrame(1, Vector3.Zero, ease);
        ElementCompositionPreview.SetIsTranslationEnabled(icon, true);
        visual.StartAnimation("Translation", move);
    }
}
