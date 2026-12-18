using System.ComponentModel;
using HydrogenPlayer.Helpers;
using HydrogenPlayer.Models;
using H.NotifyIcon;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace HydrogenPlayer.Services;

internal sealed class TrayIconService : IDisposable
{
    private readonly MainWindow _window;
    private readonly Panel _host;
    private readonly TaskbarIcon _taskbarIcon;
    private readonly MenuFlyout _menu;
    private readonly DispatcherTimer _trayRecoveryTimer;
    private int _trayRecoveryAttempts;
    private MenuFlyoutItem _trackItem = null!;
    private MenuFlyoutItem _favoriteItem = null!;
    private MenuFlyoutItem _shuffleItem = null!;
    private MenuFlyoutItem _repeatItem = null!;
    private MenuFlyoutItem _previousItem = null!;
    private MenuFlyoutItem _playItem = null!;
    private MenuFlyoutItem _pauseItem = null!;
    private MenuFlyoutItem _nextItem = null!;

    public TrayIconService(MainWindow window, Panel host)
    {
        _window = window;
        _host = host;
        _menu = CreateMenuFlyout();
        var showWindowCommand = new XamlUICommand { Label = Loc.Get("Code_TrayIconService_ShowMainWindow") };
        showWindowCommand.ExecuteRequested += (_, _) => _window.ShowMainWindow();
        _taskbarIcon = new TaskbarIcon
        {
            Id = new Guid("7F2A9C4E-2B7D-4E8A-9F6C-1A2B3C4D5E6F"),
            IconSource = new BitmapImage(new Uri("ms-appx:///Assets/HydrogenPlayer.ico")),
            ToolTipText = "Hydrogen Player",
            ContextFlyout = _menu,
            ContextMenuMode = ContextMenuMode.SecondWindow,
            NoLeftClickDelay = true,
            LeftClickCommand = showWindowCommand,
            DoubleClickCommand = showWindowCommand
        };
        _host.Children.Add(_taskbarIcon);
        App.Player.PropertyChanged += Player_PropertyChanged;
        App.Library.LibraryChanged += Library_LibraryChanged;
        RefreshMenuItems();
        UpdateToolTip();
        _trayRecoveryTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _trayRecoveryTimer.Tick += TrayRecoveryTimer_Tick;
        if (!TryCreateTrayIcon())
        {
            _trayRecoveryTimer.Start();
        }
    }

    private bool TryCreateTrayIcon()
    {
        if (_taskbarIcon.IsCreated)
        {
            return true;
        }

        try
        {
            _taskbarIcon.ForceCreate(false);
        }
        catch (Exception)
        {
            // Explorer's notification area can reject the first registration
            // while it is still starting. The timer retries shortly afterwards.
        }

        return _taskbarIcon.IsCreated;
    }

    private void TrayRecoveryTimer_Tick(object? sender, object args)
    {
        if (TryCreateTrayIcon())
        {
            _trayRecoveryTimer.Stop();
            return;
        }

        if (++_trayRecoveryAttempts >= 12)
        {
            // Keep trying at a low rate if Explorer is unavailable for longer.
            _trayRecoveryTimer.Interval = TimeSpan.FromSeconds(2);
        }
    }

    private void Library_LibraryChanged(object? sender, EventArgs e) => _window.DispatcherQueue.TryEnqueue(RefreshMenuItems);

    private void Player_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlaybackService.CurrentTrack) or
            nameof(PlaybackService.CurrentTrackTitle) or
            nameof(PlaybackService.CurrentTrackArtist) or
            nameof(PlaybackService.IsPlaying) or
            nameof(PlaybackService.IsShuffleEnabled) or
            nameof(PlaybackService.RepeatMode))
        {
            _window.DispatcherQueue.TryEnqueue(UpdateToolTip);
            _window.DispatcherQueue.TryEnqueue(RefreshMenuItems);
        }
    }

    public void UpdateToolTip()
    {
        var track = App.Player.CurrentTrack;
        _taskbarIcon.ToolTipText = track is null
            ? "Hydrogen Player"
            : $"{(App.Player.IsPlaying ? string.Empty : Loc.Get("Code_TrayIconService_PausedToolTipPrefix"))}{track.Title} - {track.Artist}";
    }

    public void UpdateAppearance(bool isDark)
    {
        _taskbarIcon.IconSource = new BitmapImage(new Uri(
            isDark ? "ms-appx:///Assets/HydrogenPlayer.ico" : "ms-appx:///Assets/HydrogenPlayer.light.ico"));
    }

    private MenuFlyout CreateMenuFlyout()
    {
        var flyout = new MenuFlyout
        {
            // Apply the dark tray styling only to this menu instead of every
            // MenuFlyoutPresenter in the application (which broke light-theme
            // context menus on other pages).
            MenuFlyoutPresenterStyle = (Style)Application.Current.Resources["TrayMenuPresenterStyle"]
        };
        _trackItem = new MenuFlyoutItem { Icon = new SymbolIcon { Symbol = Symbol.MusicInfo } };
        _favoriteItem = new MenuFlyoutItem();
        _shuffleItem = new MenuFlyoutItem
        {
            Text = Loc.Get("Code_Common_Shuffle"),
            Icon = new SymbolIcon { Symbol = Symbol.Shuffle }
        };
        _repeatItem = new MenuFlyoutItem { Icon = new SymbolIcon { Symbol = Symbol.RepeatAll } };
        _previousItem = new MenuFlyoutItem
        {
            Text = Loc.Get("Code_TrayIconService_PreviousTrack"),
            Icon = new SymbolIcon { Symbol = Symbol.Previous }
        };
        _playItem = new MenuFlyoutItem
        {
            Text = Loc.Get("Code_Common_Play"),
            Icon = new SymbolIcon { Symbol = Symbol.Play }
        };
        _pauseItem = new MenuFlyoutItem
        {
            Text = Loc.Get("Code_Common_Pause"),
            Icon = new SymbolIcon { Symbol = Symbol.Pause }
        };
        _nextItem = new MenuFlyoutItem
        {
            Text = Loc.Get("Code_TrayIconService_NextTrack"),
            Icon = new SymbolIcon { Symbol = Symbol.Next }
        };
        var settingsItem = new MenuFlyoutItem
        {
            Text = Loc.Get("Code_TrayIconService_GlobalSettings"),
            Icon = new SymbolIcon { Symbol = Symbol.Setting }
        };
        var exitItem = new MenuFlyoutItem
        {
            Text = Loc.Get("Code_TrayIconService_Exit"),
            Icon = new FontIcon { Glyph = "\uE7E8", FontSize = 16 }
        };

        BindAction(_trackItem, () => _window.ShowNowPlaying());
        BindAction(_favoriteItem, () =>
        {
            if (App.Player.CurrentTrack is Track track)
            {
                App.Library.ToggleFavorite(track);
            }
        });
        BindAction(_shuffleItem, () => App.Player.ToggleShuffle());
        // H.NotifyIcon 2.4's second-window menu has known problems with
        // MenuFlyoutSubItem. A single cycling item keeps every repeat mode
        // reachable through a reliable top-level command.
        BindAction(_repeatItem, () => App.Player.CycleRepeat());
        BindAction(_previousItem, () => App.Player.Previous());
        BindAction(_playItem, () => App.Player.Play());
        BindAction(_pauseItem, () => App.Player.Pause());
        BindAction(_nextItem, () => App.Player.Next());
        BindAction(settingsItem, () => _window.ShowSettings());
        BindAction(exitItem, () => _window.Close());

        flyout.Opening += (_, _) => RefreshMenuItems();

        flyout.Items.Add(_trackItem);
        flyout.Items.Add(new MenuFlyoutSeparator());
        flyout.Items.Add(_favoriteItem);
        flyout.Items.Add(_shuffleItem);
        flyout.Items.Add(_repeatItem);
        flyout.Items.Add(new MenuFlyoutSeparator());
        flyout.Items.Add(_previousItem);
        flyout.Items.Add(_playItem);
        flyout.Items.Add(_pauseItem);
        flyout.Items.Add(_nextItem);
        flyout.Items.Add(new MenuFlyoutSeparator());
        flyout.Items.Add(settingsItem);
        flyout.Items.Add(exitItem);
        foreach (var item in flyout.Items)
        {
            if (item is MenuFlyoutItemBase menuItem and not MenuFlyoutSeparator)
            {
                menuItem.MinWidth = 196;
            }
        }
        return flyout;
    }

    private void RefreshMenuItems()
    {
        var track = App.Player.CurrentTrack;
        var hasTrack = track is not null;
        var hasQueue = App.Player.CurrentQueue.Count > 0;
        _trackItem.Text = track?.Title ?? Loc.Get("Code_Common_NothingPlaying");
        _trackItem.IsEnabled = hasTrack;
        _favoriteItem.Text = track?.IsFavorite == true
            ? Loc.Get("Code_TrayIconService_RemoveFromFavorites")
            : Loc.Get("Code_TrayIconService_AddToFavorites");
        _favoriteItem.Icon = new FontIcon { Glyph = track?.IsFavorite == true ? "\uE735" : "\uE734", FontSize = 16 };
        _favoriteItem.IsEnabled = hasTrack;
        _shuffleItem.Icon = App.Player.IsShuffleEnabled
            ? CreateCheckIcon()
            : new SymbolIcon { Symbol = Symbol.Shuffle };
        _repeatItem.Text = App.Player.RepeatMode switch
        {
            RepeatMode.All => Loc.Get("Code_TrayIconService_RepeatAll"),
            RepeatMode.One => Loc.Get("Code_TrayIconService_RepeatOne"),
            _ => Loc.Get("Code_TrayIconService_RepeatOff")
        };
        _repeatItem.Icon = new SymbolIcon
        {
            Symbol = App.Player.RepeatMode == RepeatMode.One ? Symbol.RepeatOne : Symbol.RepeatAll
        };
        _previousItem.IsEnabled = hasQueue;
        _playItem.IsEnabled = hasTrack && !App.Player.IsPlaying;
        _pauseItem.IsEnabled = hasTrack && App.Player.IsPlaying;
        _nextItem.IsEnabled = App.Player.CanGoNext;
    }

    private static FontIcon CreateCheckIcon() => new() { Glyph = "\uE73E", FontSize = 12 };

    private static void BindAction(MenuFlyoutItem item, Action action)
    {
        long lastInvoked = 0;

        void InvokeOnce()
        {
            var now = Environment.TickCount64;
            if (now - lastInvoked < 250)
            {
                return;
            }

            lastInvoked = now;
            action();
        }

        // H.NotifyIcon's second-window mode hides the flyout on Tapped. Handle
        // both events so pointer clicks and keyboard/automation Invoke both run
        // exactly one action.
        item.Click += (_, _) => InvokeOnce();
        item.Tapped += (_, _) => InvokeOnce();
    }

    public void Dispose()
    {
        _trayRecoveryTimer.Stop();
        _trayRecoveryTimer.Tick -= TrayRecoveryTimer_Tick;
        App.Player.PropertyChanged -= Player_PropertyChanged;
        App.Library.LibraryChanged -= Library_LibraryChanged;
        _host.Children.Remove(_taskbarIcon);
        _taskbarIcon.Dispose();
    }
}

/// <summary>
/// Gives the tray menu a compact, dark WinUI surface after its presenter is
/// hosted in H.NotifyIcon's separate window.
/// </summary>
public static class TrayMenuPresenterBehavior
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled",
        typeof(bool),
        typeof(TrayMenuPresenterBehavior),
        new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject dependencyObject) =>
        (bool)dependencyObject.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject dependencyObject, bool value) =>
        dependencyObject.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs args)
    {
        if (dependencyObject is not MenuFlyoutPresenter presenter)
        {
            return;
        }

        presenter.Loaded -= OnPresenterLoaded;
        if ((bool)args.NewValue)
        {
            presenter.Loaded += OnPresenterLoaded;
        }
    }

    private static void OnPresenterLoaded(object sender, RoutedEventArgs args)
    {
        if (sender is not MenuFlyoutPresenter presenter)
        {
            return;
        }

        ApplyAppearance(presenter);
    }

    private static void ApplyAppearance(MenuFlyoutPresenter presenter)
    {
        presenter.RequestedTheme = ElementTheme.Dark;
        presenter.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 48, 48, 48));
        presenter.BorderBrush = null;
        presenter.BorderThickness = new Thickness(0);
        presenter.CornerRadius = new CornerRadius(8);
    }
}
