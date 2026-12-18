using Microsoft.UI.Input;
using Windows.UI.Core;
using HydrogenPlayer.Controls;
using HydrogenPlayer.Helpers;
using HydrogenPlayer.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace HydrogenPlayer;

public sealed partial class MainWindow
{
    private readonly DispatcherTimer _sleepClock = new() { Interval = TimeSpan.FromSeconds(1) };
    private DateTimeOffset? _stopAt;

    private void InitializeListeningTools()
    {
        _sleepClock.Tick += (_, _) => RefreshTimer();
        App.Player.TrackStopCompleted += RefreshTimer;
        Closed += (_, _) => App.Player.TrackStopCompleted -= RefreshTimer;

    }

    private readonly Dictionary<Chord, string> _arrowShortcuts = new();

    private void OnArrowShortcut(object sender, KeyRoutedEventArgs e)
    {
        if (_isSavingOnClose || e.Handled || e.Key is < VirtualKey.Left or > VirtualKey.Down ||
            FocusManager.GetFocusedElement(RootGrid.XamlRoot) is TextBox or RichEditBox or PasswordBox) return;
        static bool Down(VirtualKey key) => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
        var mods = VirtualKeyModifiers.None;
        if (Down(VirtualKey.Control)) mods |= VirtualKeyModifiers.Control;
        if (Down(VirtualKey.Shift)) mods |= VirtualKeyModifiers.Shift;
        if (Down(VirtualKey.Menu)) mods |= VirtualKeyModifiers.Menu;
        if (!_arrowShortcuts.TryGetValue(new Chord(mods, e.Key), out var action)) return;
        e.Handled = true;
        RunShortcut(action);
    }

    internal void ApplyShortcuts(bool editing = false)
    {
        RootGrid.KeyboardAccelerators.Clear();
        RootGrid.PreviewKeyDown -= OnArrowShortcut;
        _arrowShortcuts.Clear();
        if (editing) return;
        RootGrid.PreviewKeyDown += OnArrowShortcut;
        var used = new HashSet<Chord>();
        foreach (var item in Shortcut.All)
        {
            var chord = item.Current;
            if (!chord.Valid || !used.Add(chord)) continue;
            // Lists consume arrows before KeyboardAccelerator runs.
            if (chord.Key is >= VirtualKey.Left and <= VirtualKey.Down)
            {
                _arrowShortcuts[chord] = item.Id;
                continue;
            }
            var accelerator = new KeyboardAccelerator { Key = chord.Key, Modifiers = chord.Mods };
            accelerator.Invoked += (_, args) =>
            {
                if (_isSavingOnClose) return;
                if (FocusManager.GetFocusedElement(RootGrid.XamlRoot) is TextBox or RichEditBox or PasswordBox &&
                    chord.Key is VirtualKey.A or VirtualKey.C or VirtualKey.X or VirtualKey.V or VirtualKey.Y or VirtualKey.Z
                        or VirtualKey.Left or VirtualKey.Right or VirtualKey.Up or VirtualKey.Down or VirtualKey.Space) return;
                args.Handled = true;
                RunShortcut(item.Id);
            };
            RootGrid.KeyboardAccelerators.Add(accelerator);
        }
        var timer = Shortcut.All.Single(s => s.Id == "Timer").Current;
        if (PlayerBarHost.Child is PlayerBar playerBar)
        {
            playerBar.SetTimerToolTip(Loc.Get("Code_MainWindow_ListeningToolsToolTip") + (timer.Valid ? " · " + timer : ""));
        }
    }

    private void RunShortcut(string action)
    {
        switch (action)
        {
            case "Search": SelectNavigationItem("search"); break;
            case "Timer": ShowTimerPanelAtPlayerBar(); break;
            case "Play": if (App.Player.HasCurrentTrack) App.Player.TogglePlayPause(); break;
            case "Previous": App.Player.Previous(); break;
            case "Next": App.Player.Next(); break;
            case "Louder": App.Player.SetVolume(App.Player.Volume + 0.05); break;
            case "Quieter": App.Player.SetVolume(App.Player.Volume - 0.05); break;
        }
    }

    public void ShowTimerPanel(FrameworkElement anchor) => TimerPanel.ShowAt(anchor);

    private void ShowTimerPanelAtPlayerBar()
    {
        if (PlayerBarHost.Child is PlayerBar playerBar && PlayerBarHost.Visibility == Visibility.Visible)
        {
            ShowTimerPanel(playerBar.TimerButtonElement);
        }
        else
        {
            ShowTimerPanel(RootGrid);
        }
    }

    private void EditShortcuts_Click(object sender, RoutedEventArgs args)
    {
        TimerPanel.Hide();
        Navigate(typeof(Views.SettingsPage));
        (ContentFrame.Content as Views.SettingsPage)?.SelectSection("keys");
    }

    private void TimerPanel_Opening(object sender, object args) => RefreshTimer();

    private void StartTimer_Click(object sender, RoutedEventArgs e)
    {
        var minutes = sender is Button { Tag: string preset } ? int.Parse(preset) : TimerMinutes.Value;
        if (!double.IsFinite(minutes)) return;
        App.Player.StopAfterTrack = false;
        _stopAt = DateTimeOffset.UtcNow.AddMinutes(Math.Clamp(Math.Round(minutes), 1, 720));
        _sleepClock.Start();
        RefreshTimer();
    }

    private void FinishSong_Click(object sender, RoutedEventArgs e)
    {
        if (!App.Player.HasCurrentTrack) return;
        _sleepClock.Stop();
        _stopAt = null;
        App.Player.StopAfterTrack = true;
        RefreshTimer();
    }

    private void CancelTimer_Click(object sender, RoutedEventArgs e)
    {
        _sleepClock.Stop();
        _stopAt = null;
        App.Player.StopAfterTrack = false;
        RefreshTimer();
    }

    private void RefreshTimer()
    {
        var remaining = _stopAt - DateTimeOffset.UtcNow;
        if (remaining <= TimeSpan.Zero)
        {
            _sleepClock.Stop();
            _stopAt = null;
            remaining = null;
            App.Player.PauseForTimer();
        }

        var end = App.Player.StopAfterTrack;
        var active = end || remaining.HasValue;
        FinishSong.IsEnabled = App.Player.HasCurrentTrack && !end;
        CancelTimer.IsEnabled = active;
        TimerStatus.Text = end
            ? Loc.Get("Code_MainWindow_TimerAfterTrackStatus")
            : Loc.Get("Code_MainWindow_TimerDefaultStatus");
        if (remaining is TimeSpan duration)
        {
            var t = TimeSpan.FromSeconds(Math.Ceiling(duration.TotalSeconds));
            TimerStatus.Text = Loc.Format("Code_MainWindow_TimerScheduledPauseStatus", _stopAt!.Value.ToLocalTime().ToString("HH:mm"), t.ToString(@"hh\:mm\:ss"));
        }
    }
}
