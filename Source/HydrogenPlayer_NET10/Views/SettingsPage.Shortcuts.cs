using HydrogenPlayer.Helpers;
using HydrogenPlayer.Models;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI.Core;

namespace HydrogenPlayer.Views;

public sealed partial class SettingsPage
{
    private void RenderKeys()
    {
        KeyRows.Children.Clear();
        foreach (var item in Shortcut.All)
        {
            var row = new Grid { Padding = new Thickness(16, 10, 16, 10), CornerRadius = new CornerRadius(10) };
            row.Style = (Style)Resources["KeyRowStyle"];
            row.Children.Add(new TextBlock { Text = item.Label, VerticalAlignment = VerticalAlignment.Center });
            var edit = new Button { Content = item.Current.ToString(), Width = 208, HorizontalAlignment = HorizontalAlignment.Right };
            edit.Click += async (_, _) => await RecordKeyAsync(item);
            row.Children.Add(edit);
            KeyRows.Children.Add(row);
        }
    }

    private async Task RecordKeyAsync(Shortcut item)
    {
        if (App.MainWindow is not MainWindow window) return;
        var preview = new TextBlock { Text = Loc.Get("Code_SettingsPage_Shortcuts_PressCombination"), FontSize = 22, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        var help = Loc.Get("Code_SettingsPage_Shortcuts_Help");
        var hint = new TextBlock { Text = help, TextWrapping = TextWrapping.Wrap, MaxWidth = 390 };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, RequestedTheme = ActualTheme, Title = item.Label,
            Content = new StackPanel { Spacing = 12, Children = { preview, hint } },
            PrimaryButtonText = Loc.Get("Code_Common_Save"), IsPrimaryButtonEnabled = false,
            SecondaryButtonText = Loc.Get("Code_Common_Clear"), CloseButtonText = Loc.Get("Code_Common_Cancel")
        };
        Chord pending = default;
        dialog.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is VirtualKey.Escape or VirtualKey.Tab or VirtualKey.Enter or VirtualKey.Control
                or VirtualKey.Menu or VirtualKey.Shift or VirtualKey.LeftControl or VirtualKey.RightControl
                or VirtualKey.LeftShift or VirtualKey.RightShift or VirtualKey.LeftMenu or VirtualKey.RightMenu) return;
            static bool Down(VirtualKey k) => InputKeyboardSource.GetKeyStateForCurrentThread(k).HasFlag(CoreVirtualKeyStates.Down);
            if (e.Key == VirtualKey.Space && !Down(VirtualKey.Control) && !Down(VirtualKey.Menu)) return;
            e.Handled = true;
            var mods = VirtualKeyModifiers.None;
            if (Down(VirtualKey.Control)) mods |= VirtualKeyModifiers.Control;
            if (Down(VirtualKey.Menu)) mods |= VirtualKeyModifiers.Menu;
            if (Down(VirtualKey.Shift)) mods |= VirtualKeyModifiers.Shift;
            pending = new Chord(mods, e.Key);
            var conflict = Shortcut.All.FirstOrDefault(s => s != item && s.Current == pending);
            preview.Text = pending.ToString();
            hint.Text = !pending.Valid ? Loc.Get("Code_SettingsPage_Shortcuts_InvalidKey") + help :
                conflict != null ? Loc.Format("Code_SettingsPage_Shortcuts_Conflict", conflict.Label) : Loc.Get("Code_SettingsPage_Shortcuts_ReadyToSave");
            dialog.IsPrimaryButtonEnabled = pending.Valid && conflict == null;
        };

        window.ApplyShortcuts(editing: true);
        try
        {
            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.None) return;
            _library.State.Settings.Shortcuts[item.Id] = result == ContentDialogResult.Primary ? pending.Code : "";
            _library.SaveInBackground();
            RenderKeys();
        }
        finally { window.ApplyShortcuts(); }
    }

    private async void ResetKeys_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = Loc.Get("Code_SettingsPage_Shortcuts_ResetTitle"), Content = Loc.Get("Code_SettingsPage_Shortcuts_ResetContent"),
            PrimaryButtonText = Loc.Get("Code_SettingsPage_Shortcuts_ResetButton"), CloseButtonText = Loc.Get("Code_Common_Cancel"), XamlRoot = XamlRoot, RequestedTheme = ActualTheme
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        _library.State.Settings.Shortcuts.Clear();
        _library.SaveInBackground();
        (App.MainWindow as MainWindow)?.ApplyShortcuts();
        RenderKeys();
    }
}
