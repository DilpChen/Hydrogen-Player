using HydrogenPlayer.Helpers;
using HydrogenPlayer.Plugins;
using HydrogenPlayer.Plugins.Abstractions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinRT.Interop;

namespace HydrogenPlayer.Views;

public sealed partial class PluginsPage
{
    private TextBlock? _summary;
    private readonly DispatcherTimer _delay = new() { Interval = TimeSpan.FromMilliseconds(135) };
    private (LoadedPlugin Plugin, string Key, int Value)? _pending;

    private void SaveRange()
    {
        _delay.Stop();
        if (_pending is not { } setting) return;
        _pending = null;
        Update(setting.Plugin, setting.Key, setting.Value);
        if (setting.Key == "Blur" && IsLoaded &&
            Host.Active(setting.Plugin.Manifest.Id) == setting.Plugin &&
            Selected is { } item && item.Manifest.Id == setting.Plugin.Manifest.Id &&
            setting.Plugin.Instance is IBackdropProvider)
            LoadPreview(item);
    }

    private void BuildOptions(LoadedPlugin plugin)
    {
        if (plugin.Instance is IPluginSummary)
        {
            _summary = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, LineHeight = 24 };
            AddRow(_summary);
            RefreshSummary();
            _clock.Start();
        }
        if (plugin.Instance is not IPluginPreferences preferences) return;
        var settings = plugin.Context.Settings;
        foreach (var option in preferences.GetOptions(Chinese))
        {
            switch (option)
            {
                case ToggleOption toggle:
                    var control = new ToggleSwitch
                    {
                        IsOn = settings.Get(toggle.Key, toggle.Default), OnContent = "", OffContent = "",
                        MinWidth = 0, Width = 52
                    };
                    Label(control, toggle.Label);
                    control.Toggled += (_, _) => { SaveRange(); Update(plugin, toggle.Key, control.IsOn); };
                    AddRow(WithLabel(option.Label, control));
                    break;
                case RangeOption range:
                    var slider = new Slider
                    {
                        Minimum = range.Min, Maximum = range.Max, StepFrequency = range.Step,
                        Value = Math.Clamp(settings.Get(range.Key, range.Default), range.Min, range.Max)
                    };
                    Label(slider, range.Label);
                    var value = new TextBlock { Text = slider.Value.ToString("0"), VerticalAlignment = VerticalAlignment.Center };
                    var stack = new StackPanel();
                    stack.Children.Add(WithLabel(range.Label, value));
                    stack.Children.Add(slider);
                    slider.ValueChanged += (_, e) =>
                    {
                        var next = (int)Math.Round(e.NewValue);
                        value.Text = next.ToString();
                        if (_pending is { } old && old.Key != range.Key) SaveRange();
                        _pending = (plugin, range.Key, next);
                        _delay.Stop();
                        _delay.Start();
                    };
                    AddRow(stack);
                    break;
                case PictureOption picture:
                    var pick = new Button { Content = Loc.Get("Ext_ChoosePicture") };
                    var reset = new Button { Content = Loc.Get("Ext_ResetPicture"),
                        IsEnabled = !string.IsNullOrEmpty(settings.Get(option.Key, "")) };
                    pick.Click += async (_, _) =>
                    {
                        try
                        {
                            pick.IsEnabled = false;
                            var path = FileDialogService.PickFile(WindowNative.GetWindowHandle(App.MainWindow), picture.Label,
                                Loc.Get("Ext_ImageType"), "*.png;*.jpg;*.jpeg;*.webp;*.bmp");
                            if (path == null) return;
                            var suffix = Path.GetExtension(path).ToLowerInvariant();
                            if (suffix is not (".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp"))
                                throw new InvalidDataException(Loc.Get("Ext_BadImage"));
                            await MainWindow.ReadBackdropAsync(path);
                            if (Host.Active(plugin.Manifest.Id) != plugin) return;
                            var name = "image-" + Guid.NewGuid().ToString("N") + suffix;
                            File.Copy(path, Path.Combine(plugin.Context.PluginDirectory, name));
                            SetPicture(plugin, picture.Key, name);
                            reset.IsEnabled = true;
                        }
                        catch (Exception ex) { Report(ex); }
                        finally { pick.IsEnabled = true; }
                    };
                    reset.Click += (_, _) =>
                    {
                        try { SetPicture(plugin, picture.Key, ""); reset.IsEnabled = false; }
                        catch (Exception ex) { Report(ex); }
                    };
                    AddRow(WithLabel(option.Label, new StackPanel
                    {
                        Orientation = Orientation.Horizontal, Spacing = 8, Children = { pick, reset }
                    }));
                    break;
            }
        }
    }

    private void SetPicture(LoadedPlugin plugin, string key, string value)
    {
        var old = plugin.Context.Settings.Get(key, "");
        Host.ChangeSetting(plugin, key, value);
        if (Selected is { } item && item.Manifest.Id == plugin.Manifest.Id) LoadPreview(item);
        // Only discard the previous managed copy, never the user's original image.
        if (System.Text.RegularExpressions.Regex.IsMatch(old, @"\Aimage-[0-9a-f]{32}\.(png|jpg|jpeg|webp|bmp)\z"))
            File.Delete(Path.Combine(plugin.Context.PluginDirectory, old));
    }

    private void Update<T>(LoadedPlugin plugin, string key, T value)
    {
        try { Host.ChangeSetting(plugin, key, value); }
        catch (Exception ex) { Report(ex); }
    }

    private void RefreshSummary()
    {
        try
        {
            if (_summary == null || Selected is not { } item ||
                Host.Active(item.Manifest.Id)?.Instance is not IPluginSummary summary) return;
            var text = summary.GetSummary(Chinese);
            if (_summary.Text != text) _summary.Text = text;
        }
        catch (Exception ex) { _clock.Stop(); Report(ex); }
    }

    private void AddRow(UIElement content)
    {
        Options.Children.Add(new Border
        {
            Padding = new Thickness(16, 12, 16, 12), CornerRadius = new CornerRadius(9),
            Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            BorderThickness = new Thickness(1), Child = content
        });
    }

    private static Grid WithLabel(string label, FrameworkElement content)
    {
        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        Grid.SetColumn(content, 1);
        grid.Children.Add(content);
        return grid;
    }
}
