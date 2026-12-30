using Microsoft.UI.Xaml.Input;
using System.ComponentModel;
using System.Runtime.InteropServices;
using HydrogenPlayer.Controls;
using HydrogenPlayer.Helpers;
using HydrogenPlayer.Models;
using HydrogenPlayer.Plugins;
using HydrogenPlayer.Services;
using HydrogenPlayer.Views;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using Windows.Foundation;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;

namespace HydrogenPlayer;

public sealed partial class MainWindow : Window
{
    private const int MinimumLogicalWidth = 1100;
    private const int MinimumLogicalHeight = 700;
    private const uint WmGetMinMaxInfo = 0x0024;
    private const uint WmSizing = 0x0214;
    private IntPtr _windowHandle;
    private SubclassProc? _windowSubclassProc;
    private bool _isEnforcingMinimumSize;
    private bool _isFullscreen;
    private bool _wasMaximizedBeforeFullscreen;
    private bool _navigationPaneWasVisible;
    private bool _navigationPaneToggleWasVisible;
    private bool _isRestoringWindowState;
    private bool _isSavingOnClose;
    private bool _allowClose;
    private bool _playbackErrorDialogVisible;
    private bool _libraryLoadFailed;
    private RectInt32? _lastNormalBounds;
    private TrayIconService? _trayIconService;
    private Task? _applicationServicesTask;

    public event EventHandler? FullscreenChanged;

    public bool IsFullscreen => _isFullscreen;

    public MainWindow()
    {
        InitializeComponent();
        App.MainWindow = this;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        ConfigureWindowSizeLimits();
        ConfigureTitleBar();
        ApplyAppearance();
        InitializeListeningTools();
        App.Plugins.PluginsChanged += UpdateExtensionBackdrop;
        App.Plugins.PluginsChanged += UpdateCompoundBadge;
        App.Plugins.AppearanceChanged += UpdateExtensionBackdrop;
        IconMotion.Attach(RootGrid);
        RootGrid.Loaded += MainWindow_Loaded;
        ContentFrame.Navigated += ContentFrame_Navigated;
        AppWindow.Changed += AppWindow_Changed;
        var playerBar = new PlayerBar
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        playerBar.OpenNowPlayingRequested += (_, _) => SelectNavigationItem("nowplaying");
        PlayerBarHost.Child = playerBar;
        App.Player.PropertyChanged += Player_PropertyChanged;
        App.Player.PlaybackError += Player_PlaybackError;
        UpdatePlayerBarVisibility();
        AppWindow.Closing += AppWindow_Closing;
        Closed += (_, _) => _trayIconService?.Dispose();
        Navigate(typeof(LibraryPage));
    }

    private void ConfigureWindowSizeLimits()
    {
        _windowHandle = WindowNative.GetWindowHandle(this);
        _windowSubclassProc = WindowSubclassProc;
        SetWindowSubclass(_windowHandle, _windowSubclassProc, UIntPtr.Zero, UIntPtr.Zero);
    }

    private IntPtr WindowSubclassProc(
        IntPtr hWnd,
        uint message,
        UIntPtr wParam,
        IntPtr lParam,
        UIntPtr idSubclass,
        UIntPtr refData)
    {
        if (message == WmGetMinMaxInfo)
        {
            var minimum = GetMinimumPixelSize(hWnd);
            var info = Marshal.PtrToStructure<MinMaxInfo>(lParam);
            info.MinTrackSize.X = minimum.Width;
            info.MinTrackSize.Y = minimum.Height;
            Marshal.StructureToPtr(info, lParam, false);
            return IntPtr.Zero;
        }

        if (message == WmSizing)
        {
            var minimum = GetMinimumPixelSize(hWnd);
            var minimumWidth = minimum.Width;
            var minimumHeight = minimum.Height;
            var edge = (int)(ulong)wParam;
            var rect = Marshal.PtrToStructure<WindowRect>(lParam);
            var width = rect.Right - rect.Left;
            var height = rect.Bottom - rect.Top;
            if (width < minimumWidth)
            {
                if (edge is 1 or 4 or 7)
                {
                    rect.Left = rect.Right - minimumWidth;
                }
                else
                {
                    rect.Right = rect.Left + minimumWidth;
                }
            }

            if (height < minimumHeight)
            {
                if (edge is 3 or 4 or 5)
                {
                    rect.Top = rect.Bottom - minimumHeight;
                }
                else
                {
                    rect.Bottom = rect.Top + minimumHeight;
                }
            }

            Marshal.StructureToPtr(rect, lParam, false);
            return new IntPtr(1);
        }

        return DefSubclassProc(hWnd, message, wParam, lParam);
    }

    private static SizeInt32 GetMinimumPixelSize(IntPtr hWnd)
    {
        var dpi = GetDpiForWindow(hWnd);
        var scale = dpi == 0 ? 1 : dpi / 96.0;
        var width = (int)Math.Ceiling(MinimumLogicalWidth * scale);
        var height = (int)Math.Ceiling(MinimumLogicalHeight * scale);
        var monitor = MonitorFromWindow(hWnd, 2);
        if (monitor != IntPtr.Zero)
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(monitor, ref info))
            {
                width = Math.Min(width, info.WorkArea.Right - info.WorkArea.Left);
                height = Math.Min(height, info.WorkArea.Bottom - info.WorkArea.Top);
            }
        }

        return new SizeInt32(width, height);
    }

    private void UpdateCompoundBadge(object? sender, EventArgs args)
    {
        var elements = App.Plugins.ActiveElements();
        CompoundBadge.Visibility = elements == Elements.None ? Visibility.Collapsed : Visibility.Visible;
        var formula = elements.Formula();
        if (CompoundText.Text == formula) return;
        CompoundText.Text = formula;
        if (CompoundBadge.IsLoaded && elements != Elements.None) Motion.Reveal(CompoundBadge, 4, 210);
    }

    private void ConfigureTitleBar()
    {
        var isDark = RootGrid.ActualTheme == ElementTheme.Dark;
        var titleBar = AppWindow.TitleBar;
        titleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        titleBar.ButtonBackgroundColor = Windows.UI.Color.FromArgb(0, 0, 0, 0);
        titleBar.ButtonForegroundColor = isDark
            ? Windows.UI.Color.FromArgb(255, 255, 255, 255)
            : Windows.UI.Color.FromArgb(255, 27, 27, 27);
        titleBar.ButtonHoverBackgroundColor = isDark
            ? Windows.UI.Color.FromArgb(255, 43, 43, 43)
            : Windows.UI.Color.FromArgb(255, 229, 229, 229);
        titleBar.ButtonPressedBackgroundColor = isDark
            ? Windows.UI.Color.FromArgb(255, 58, 58, 58)
            : Windows.UI.Color.FromArgb(255, 213, 213, 213);
        titleBar.ButtonInactiveBackgroundColor = Windows.UI.Color.FromArgb(0, 0, 0, 0);
        titleBar.ButtonInactiveForegroundColor = isDark
            ? Windows.UI.Color.FromArgb(255, 158, 158, 158)
            : Windows.UI.Color.FromArgb(255, 107, 107, 107);
    }

    public ElementTheme CurrentTheme => RootGrid.ActualTheme;

    public void SetTheme(ApplicationTheme theme)
    {
        RootGrid.RequestedTheme = theme == ApplicationTheme.Light ? ElementTheme.Light : ElementTheme.Dark;
        ConfigureTitleBar();
        ApplyAppearance();
        App.Library.NotifyLibraryChanged();
    }

    public void ApplyAppearance()
    {
        var settings = App.Library.State.Settings;
        var isDark = RootGrid.ActualTheme == ElementTheme.Dark;
        var iconName = isDark ? "HydrogenPlayer.svg" : "HydrogenPlayer.light.svg";
        AppIconImage.Source = new SvgImageSource(new Uri($"ms-appx:///Assets/{iconName}"));
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", isDark ? "HydrogenPlayer.ico" : "HydrogenPlayer.light.ico"));
        _trayIconService?.UpdateAppearance(isDark);
        var systemAccent = App.GetSystemAccentColor();
        var accent = string.IsNullOrWhiteSpace(settings.AccentColor)
            ? systemAccent
            : AccentColorHelper.Parse(settings.AccentColor, systemAccent);
        var uiAccent = AccentColorHelper.GetUiAccent(accent, isDark);
        var onAccent = AccentColorHelper.GetContrastingForeground(uiAccent);

        // Mutate existing brushes instead of replacing them. Controls that
        // already resolved a ThemeResource keep the same brush instance, so
        // changing the accent while the app is open updates them immediately.
        SetAccentBrush(RootGrid.Resources, "AccentBlueBrush", uiAccent, 1);
        SetAccentBrush(RootGrid.Resources, "AccentOnColorBrush", onAccent, 1);
        SetAccentResources(RootGrid.Resources, accent, isDark);
        UpdateControlAccent(Application.Current.Resources, isDark, uiAccent, onAccent);

        try
        {
            switch (settings.Backdrop)
            {
                case WindowBackdropMode.None:
                    SystemBackdrop = null;
                    break;
                case WindowBackdropMode.Mica:
                    if (SystemBackdrop is not MicaBackdrop)
                        SystemBackdrop = new MicaBackdrop();
                    break;
                default:
                    if (SystemBackdrop is not DesktopAcrylicBackdrop)
                        SystemBackdrop = new DesktopAcrylicBackdrop();
                    break;
            }
        }
        catch (PlatformNotSupportedException)
        {
            SystemBackdrop = null;
        }

        // Keep the theme brushes in XAML and only update the active palette.
        var (appOpacity, paneOpacity, cardOpacity) = (SystemBackdrop, settings.Backdrop) switch
        {
            (null, _) => (1.0, 1.0, 1.0),
            (_, WindowBackdropMode.Mica) => (0.80, 0.86, 0.94),
            (_, WindowBackdropMode.Blur) => (0.22, 0.32, 0.74),
            _ => (0.55, 0.65, 0.88)
        };
        var palette = Application.Current.Resources.ThemeDictionaries[isDark ? "Dark" : "Light"] as ResourceDictionary;
        if (palette?["AppBackgroundBrush"] is SolidColorBrush background)
            background.Opacity = appOpacity;
        if (palette?["PaneBackgroundBrush"] is SolidColorBrush pane)
            pane.Opacity = paneOpacity;
        if (palette?["CardBackgroundBrush"] is SolidColorBrush card)
            card.Opacity = cardOpacity;
        if (palette?["SubtleBackgroundBrush"] is SolidColorBrush subtle)
            subtle.Opacity = cardOpacity;
        ApplyBackdropChrome(_backdropActive);
    }

    // WinUI templates alias these brushes via StaticResource. Change their
    // colors in place so existing controls update, preserving state opacity.
    private static void UpdateControlAccent(ResourceDictionary resources, bool dark, Color fill, Color foreground)
    {
        foreach (var merged in resources.MergedDictionaries)
            UpdateControlAccent(merged, dark, fill, foreground);

        foreach (var entry in resources.ThemeDictionaries)
        {
            if (entry.Key is not string name || entry.Value is not ResourceDictionary theme ||
                !(dark ? name is "Default" or "Dark" : name == "Light")) continue;

            foreach (var key in new[] { "AccentFillColorDefaultBrush", "AccentFillColorSecondaryBrush",
                "AccentFillColorTertiaryBrush", "AccentAAFillColorDefaultBrush",
                "AccentAAFillColorSecondaryBrush", "AccentAAFillColorTertiaryBrush", "AccentBlueBrush" })
                if (theme.TryGetValue(key, out var value) && value is SolidColorBrush brush)
                    brush.Color = fill;

            foreach (var key in new[] { "TextOnAccentFillColorPrimaryBrush",
                "TextOnAccentAAFillColorPrimaryBrush", "TextOnAccentFillColorSecondaryBrush", "AccentOnColorBrush" })
                if (theme.TryGetValue(key, out var value) && value is SolidColorBrush brush)
                    brush.Color = Color.FromArgb(brush.Color.A, foreground.R, foreground.G, foreground.B);
        }
    }

    private static void SetAccentResources(ResourceDictionary resources, Color accent, bool isDark)
    {
        var fill = AccentColorHelper.GetUiAccent(accent, isDark);
        var onAccent = AccentColorHelper.GetContrastingForeground(fill);
        var onAccentSecondary = Color.FromArgb(0x99, onAccent.R, onAccent.G, onAccent.B);

        var colors = new (string Key, Color Color)[]
        {
            ("SystemAccentColor", accent),
            ("SystemAccentColorLight1", AccentColorHelper.Adjust(accent, 0.35)),
            ("SystemAccentColorLight2", AccentColorHelper.Adjust(accent, 0.55)),
            ("SystemAccentColorLight3", AccentColorHelper.Adjust(accent, 0.75)),
            ("SystemAccentColorDark1", AccentColorHelper.Adjust(accent, -0.25)),
            ("SystemAccentColorDark2", AccentColorHelper.Adjust(accent, -0.45)),
            ("SystemAccentColorDark3", AccentColorHelper.Adjust(accent, -0.65))
        };
        var brushes = new (string Key, Color Color, double? Opacity)[]
        {
            ("AccentFillColorDefaultBrush", fill, 1),
            ("AccentFillColorSecondaryBrush", fill, 0.9),
            ("AccentFillColorTertiaryBrush", fill, 0.8),
            ("AccentFillColorSelectedTextBackgroundBrush", accent, 1),
            ("AccentAAFillColorDefaultBrush", fill, 1),
            ("AccentAAFillColorSecondaryBrush", fill, 0.9),
            ("AccentAAFillColorTertiaryBrush", fill, 0.8),
            ("SystemControlBackgroundAccentBrush", fill, 1),
            ("SystemControlHighlightAccentBrush", fill, 1),
            ("SystemControlHighlightAltAccentBrush", fill, 1),
            ("SystemControlDisabledAccentBrush", fill, 0.38),
            ("SystemControlRevealFocusVisualBrush", fill, 1),
            ("ProgressBarForeground", fill, 1),
            ("ProgressRingForegroundThemeBrush", fill, 1),
            ("NavigationViewSelectionIndicatorForeground", fill, 1),
            ("SliderTrackValueFill", fill, 1),
            ("SliderTrackValueFillPointerOver", fill, 1),
            ("SliderTrackValueFillPressed", fill, 1),
            ("SliderThumbBackground", fill, 1),
            ("SliderThumbBackgroundPointerOver", fill, 0.9),
            ("SliderThumbBackgroundPressed", fill, 0.8),
            ("AccentButtonBackground", fill, 1),
            ("AccentButtonBackgroundPointerOver", fill, 0.9),
            ("AccentButtonBackgroundPressed", fill, 0.8),
            ("AccentButtonForeground", onAccent, 1),
            ("AccentButtonForegroundPointerOver", onAccent, 1),
            ("AccentButtonForegroundPressed", onAccentSecondary, 1),
            ("ToggleSwitchKnobFillOn", onAccent, 1),
            ("ToggleSwitchKnobFillOnPointerOver", onAccent, 1),
            ("ToggleSwitchKnobFillOnPressed", onAccent, 1),
            ("ToggleSwitchFillOnPressed", fill, 0.8),
            ("ToggleSwitchFillOn", fill, 1),
            ("ToggleSwitchFillOnPointerOver", fill, 1),
            ("ToggleSwitchStrokeOn", fill, 1),
            ("CheckBoxCheckBackgroundFillChecked", fill, 1),
            ("CheckBoxCheckBackgroundFillCheckedPointerOver", fill, 1),
            ("CheckBoxCheckBackgroundFillIndeterminate", fill, 1),
            ("CheckBoxCheckBackgroundFillIndeterminatePointerOver", fill, 1),
            ("CheckBoxCheckBackgroundStrokeChecked", fill, 1),
            ("CheckBoxCheckBackgroundStrokeCheckedPointerOver", fill, 1),
            ("CheckBoxCheckBackgroundStrokeCheckedPressed", fill, 1),
            ("CheckBoxCheckBackgroundStrokeIndeterminate", fill, 1),
            ("CheckBoxCheckBackgroundStrokeIndeterminatePressed", fill, 1),
            ("RadioButtonOuterEllipseCheckedFill", fill, 1),
            ("RadioButtonOuterEllipseCheckedFillPointerOver", fill, 1),
            ("RadioButtonOuterEllipseCheckedStroke", fill, 1),
            ("RadioButtonCheckGlyphStrokeChecked", onAccent, 1),
            ("RadioButtonCheckGlyphStrokeCheckedPointerOver", onAccent, 1),
            ("SystemControlHighlightListAccentHighBrush", fill, null),
            ("SystemControlHighlightListAccentMediumBrush", fill, null),
            ("SystemControlHighlightListAccentLowBrush", fill, null),
            ("SystemControlHighlightListAccentVeryHighBrush", fill, null),
            ("SystemControlHighlightListAccentMediumLowBrush", fill, null),
            ("SystemControlHighlightAltListAccentHighBrush", fill, null),
            ("SystemControlHighlightAltListAccentMediumBrush", fill, null),
            ("SystemControlHighlightAltListAccentLowBrush", fill, null),
            ("TextOnAccentFillColorDefaultBrush", onAccent, 1),
            ("TextOnAccentFillColorPrimaryBrush", onAccent, 1),
            ("TextOnAccentFillColorSecondaryBrush", onAccentSecondary, 1),
            ("TextOnAccentFillColorSelectedTextBrush", onAccent, 1),
            ("TextOnAccentAAFillColorPrimaryBrush", onAccent, 1),
            ("TextOnAccentAAFillColorSecondaryBrush", onAccentSecondary, 1)
        };

        // Scope custom colors to the window, leaving WinUI theme dictionaries intact.
        foreach (var (key, color) in colors)
        {
            resources[key] = color;
            SetAccentBrush(resources, key + "Brush", color, 1);
        }

        foreach (var (key, color, opacity) in brushes)
        {
            SetAccentBrush(resources, key, color, opacity ?? 1);
        }

    }

    private static void SetAccentBrush(ResourceDictionary resources, string key, Color color, double opacity)
    {
        if (resources.TryGetValue(key, out var value) && value is SolidColorBrush brush)
        {
            brush.Color = color;
            brush.Opacity = opacity;
            return;
        }

        resources[key] = new SolidColorBrush(color) { Opacity = opacity };
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        await InitializeApplicationServicesAsync();
    }

    private Task InitializeApplicationServicesAsync() =>
        _applicationServicesTask ??= InitializeApplicationServicesCoreAsync();

    private async Task InitializeApplicationServicesCoreAsync()
    {
        try
        {
            await App.Library.InitializeAsync();
            App.ApplyTheme(App.Library.State.Settings.Theme);
            App.Player.ApplyLibrarySettings();
            ApplyShortcuts();

            SetTrayIconEnabled(App.Library.State.Settings.ShowTrayIcon);
            RestoreWindowState();
            EnforceMinimumSize();
        }
        catch (Exception exception)
        {
            _libraryLoadFailed = true;
            try
            {
                SetTrayIconEnabled(enabled: true);
                Directory.CreateDirectory(App.Library.DataDirectory);
                File.AppendAllText(
                    Path.Combine(App.Library.DataDirectory, "errors.log"),
                    $"{DateTimeOffset.Now:O} initialization {exception}{Environment.NewLine}");
            }
            catch
            {
            }

            await ShowLibraryLoadFailureAsync(exception);
        }
        finally
        {
            // Activation arguments must never wait forever for a window whose
            // library could not be loaded. The error UI is shown afterwards.
            App.WindowReady();
        }
    }

    private async Task ShowLibraryLoadFailureAsync(Exception exception)
    {
        var canRecover = exception is CorruptLibraryException { BackupPath: not null };
        var dialog = new ContentDialog
        {
            RequestedTheme = RootGrid.ActualTheme,
            XamlRoot = RootGrid.XamlRoot,
            Title = Loc.Get("Code_MainWindow_LibraryLoadFailedTitle"),
            Content = exception.Message,
            CloseButtonText = Loc.Get("Code_Common_OK")
        };
        if (canRecover)
        {
            dialog.PrimaryButtonText = Loc.Get("Code_MainWindow_BackupAndRebuildLibrary");
        }

        if (await dialog.ShowAsync() == ContentDialogResult.Primary && canRecover)
        {
            await RecoverLibraryAsync();
        }
    }

    private async Task RecoverLibraryAsync()
    {
        try
        {
            await App.Library.RecoverAsync();
            _libraryLoadFailed = false;
            var settings = App.Library.State.Settings;
            App.ApplyTheme(settings.Theme);
            App.Player.ApplyLibrarySettings();
            ApplyShortcuts();
            SetTrayIconEnabled(false);
            SetTrayIconEnabled(settings.ShowTrayIcon);
            RestoreWindowState();
            App.ApplyAppearance();
        }
        catch (Exception exception)
        {
            _libraryLoadFailed = true;
            try
            {
                File.AppendAllText(
                    Path.Combine(App.Library.DataDirectory, "errors.log"),
                    $"{DateTimeOffset.Now:O} recovery {exception}{Environment.NewLine}");
            }
            catch
            {
            }

            var dialog = new ContentDialog
            {
                RequestedTheme = RootGrid.ActualTheme,
                XamlRoot = RootGrid.XamlRoot,
                Title = Loc.Get("Code_MainWindow_LibraryRebuildFailedTitle"),
                Content = exception.Message,
                CloseButtonText = Loc.Get("Code_Common_OK")
            };
            await dialog.ShowAsync();
        }
    }

    private void RestoreWindowState()
    {
        var settings = App.Library.State.Settings;
        var scale = GetWindowScale();
        var width = Math.Max(MinimumLogicalWidth, settings.WindowWidth > 0 ? settings.WindowWidth : 1280);
        var height = Math.Max(MinimumLogicalHeight, settings.WindowHeight > 0 ? settings.WindowHeight : 800);
        RectInt32? savedPixelBounds = settings.WindowLeftPx is int leftPx &&
            settings.WindowTopPx is int topPx &&
            settings.WindowWidthPx is int widthPx && widthPx > 0 &&
            settings.WindowHeightPx is int heightPx && heightPx > 0
                ? new RectInt32(leftPx, topPx, widthPx, heightPx)
                : null;
        var pixelWidth = savedPixelBounds?.Width ?? (int)Math.Ceiling(width * scale);
        var pixelHeight = savedPixelBounds?.Height ?? (int)Math.Ceiling(height * scale);
        var savedBounds = savedPixelBounds ?? new RectInt32(
            (int)Math.Round(settings.WindowLeft * scale),
            (int)Math.Round(settings.WindowTop * scale),
            pixelWidth,
            pixelHeight);
        // Physical coordinates identify the monitor even when its DPI differs
        // from the primary display. A disconnected monitor falls back to the
        // nearest available work area instead of leaving the window off-screen.
        var displayArea = settings.HasLaunchedBefore
            ? DisplayArea.GetFromRect(savedBounds, DisplayAreaFallback.Nearest)
            : DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
        var workArea = displayArea.WorkArea;
        pixelWidth = Math.Clamp(pixelWidth, 1, Math.Max(1, workArea.Width));
        pixelHeight = Math.Clamp(pixelHeight, 1, Math.Max(1, workArea.Height));
        RectInt32? restoredBounds = null;

        _isRestoringWindowState = true;
        try
        {
            if (AppWindow.Presenter is not OverlappedPresenter presenter)
            {
                return;
            }

            presenter.Restore();
            var savedLeft = savedPixelBounds?.X ?? (int)Math.Round(settings.WindowLeft * scale);
            var savedTop = savedPixelBounds?.Y ?? (int)Math.Round(settings.WindowTop * scale);
            var left = Math.Clamp(
                savedLeft,
                workArea.X,
                Math.Max(workArea.X, workArea.X + workArea.Width - pixelWidth));
            var top = Math.Clamp(
                savedTop,
                workArea.Y,
                Math.Max(workArea.Y, workArea.Y + workArea.Height - pixelHeight));

            if (!settings.HasLaunchedBefore)
            {
                left = workArea.X + (workArea.Width - pixelWidth) / 2;
                top = workArea.Y + (workArea.Height - pixelHeight) / 2;
                restoredBounds = new RectInt32(left, top, pixelWidth, pixelHeight);
                AppWindow.MoveAndResize(restoredBounds.Value);
            }
            else
            {
                // Move to the target monitor before maximizing; maximizing the
                // current monitor first would ignore the saved display.
                restoredBounds = new RectInt32(left, top, pixelWidth, pixelHeight);
                AppWindow.MoveAndResize(restoredBounds.Value);
                if (settings.WindowState == WindowStateMode.Maximized)
                {
                    presenter.Maximize();
                }
            }
        }
        finally
        {
            _isRestoringWindowState = false;
        }

        _lastNormalBounds = restoredBounds;
        if (restoredBounds is null && AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Restored })
        {
            _lastNormalBounds = GetCurrentBounds();
        }
    }

    private void AppWindow_Changed(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (!_isRestoringWindowState &&
            AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Restored })
        {
            _lastNormalBounds = GetCurrentBounds();
        }

        if (args.DidSizeChange)
        {
            EnforceMinimumSize();
        }
    }

    private RectInt32 GetCurrentBounds()
    {
        var position = AppWindow.Position;
        var size = AppWindow.Size;
        return new RectInt32(position.X, position.Y, size.Width, size.Height);
    }

    private double GetWindowScale()
    {
        var dpi = _windowHandle == IntPtr.Zero ? 0 : GetDpiForWindow(_windowHandle);
        return dpi == 0 ? 1 : dpi / 96.0;
    }

    private void SaveWindowState()
    {
        var settings = App.Library.State.Settings;
        settings.HasLaunchedBefore = true;
        var isMaximized = _isFullscreen
            ? _wasMaximizedBeforeFullscreen
            : AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized };
        settings.WindowState = isMaximized ? WindowStateMode.Maximized : WindowStateMode.Normal;
        var bounds = _lastNormalBounds ?? (isMaximized ? null : GetCurrentBounds());
        if (bounds is null)
        {
            return;
        }

        var normalBounds = bounds.Value;
        var scale = GetWindowScale();
        settings.WindowLeft = normalBounds.X / scale;
        settings.WindowTop = normalBounds.Y / scale;
        settings.WindowWidth = normalBounds.Width / scale;
        settings.WindowHeight = normalBounds.Height / scale;
        settings.WindowLeftPx = normalBounds.X;
        settings.WindowTopPx = normalBounds.Y;
        settings.WindowWidthPx = normalBounds.Width;
        settings.WindowHeightPx = normalBounds.Height;
    }

    private void EnforceMinimumSize()
    {
        if (_isEnforcingMinimumSize)
        {
            return;
        }

        var minimum = GetMinimumPixelSize(_windowHandle);
        var minimumWidth = minimum.Width;
        var minimumHeight = minimum.Height;
        var size = AppWindow.Size;
        if (size.Width >= minimumWidth && size.Height >= minimumHeight)
        {
            return;
        }

        _isEnforcingMinimumSize = true;
        try
        {
            AppWindow.Resize(new SizeInt32(
                Math.Max(size.Width, minimumWidth),
                Math.Max(size.Height, minimumHeight)));
        }
        finally
        {
            _isEnforcingMinimumSize = false;
        }
    }

    private void Player_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlaybackService.CurrentTrack) or nameof(PlaybackService.IsPlaying))
        {
            if (e.PropertyName == nameof(PlaybackService.CurrentTrack))
                DispatcherQueue.TryEnqueue(() => UpdateExtensionBackdrop(null, EventArgs.Empty));
            DispatcherQueue.TryEnqueue(UpdatePlayerBarVisibility);
            DispatcherQueue.TryEnqueue(UpdateTrayIcon);
        }
    }

    private void UpdateTrayIcon() => _trayIconService?.UpdateToolTip();

    public void SetTrayIconEnabled(bool enabled)
    {
        if (!enabled)
        {
            _trayIconService?.Dispose();
            _trayIconService = null;
            return;
        }

        if (_trayIconService is not null || _allowClose)
        {
            return;
        }

        _trayIconService = new TrayIconService(this, RootGrid);
        _trayIconService.UpdateAppearance(RootGrid.ActualTheme == ElementTheme.Dark);
        UpdateTrayIcon();
    }

    private void UpdatePlayerBarVisibility()
    {
        var isNowPlayingPage = ContentFrame.Content is NowPlayingPage;
        var show = App.Player.HasCurrentTrack && !isNowPlayingPage;
        if (show == (PlayerBarHost.Visibility == Visibility.Visible)) return;
        _barReveal?.Stop();
        PlayerBarHost.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show) _barReveal = Motion.Reveal(PlayerBarHost, 12, 190);
    }

    public void ToggleFullscreen()
    {
        if (_isFullscreen)
        {
            ExitFullscreen();
        }
        else
        {
            EnterFullscreen();
        }
    }

    public void EnterFullscreen()
    {
        if (_isFullscreen)
        {
            return;
        }

        _wasMaximizedBeforeFullscreen = AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized };
        _navigationPaneWasVisible = Nav.IsPaneVisible;
        _navigationPaneToggleWasVisible = Nav.IsPaneToggleButtonVisible;
        _isFullscreen = true;
        AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
        TitleBarRow.Height = new GridLength(0);
        AppTitleBar.Visibility = Visibility.Collapsed;
        Nav.IsPaneVisible = false;
        Nav.IsPaneToggleButtonVisible = false;
        FullscreenChanged?.Invoke(this, EventArgs.Empty);
        UpdatePlayerBarVisibility();
    }

    public void ExitFullscreen()
    {
        if (!_isFullscreen)
        {
            return;
        }

        _isFullscreen = false;
        AppWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            if (_wasMaximizedBeforeFullscreen)
            {
                presenter.Maximize();
            }
            else
            {
                presenter.Restore();
            }
        }

        TitleBarRow.Height = new GridLength(48);
        AppTitleBar.Visibility = Visibility.Visible;
        Nav.IsPaneVisible = _navigationPaneWasVisible;
        Nav.IsPaneToggleButtonVisible = _navigationPaneToggleWasVisible;
        FullscreenChanged?.Invoke(this, EventArgs.Empty);
        UpdatePlayerBarVisibility();
    }

    private async void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_allowClose)
        {
            return;
        }

        args.Cancel = true;
        if (_isSavingOnClose)
        {
            return;
        }

        _sleepClock.Stop();
        _isSavingOnClose = true;
        SaveWindowState();
        App.Library.BeginShutdown();
        // Stop audio, remove the tray icon and hide the window immediately.
        // The final atomic save then runs while the user already sees the app
        // as closed, so a slow disk does not delay the visible shutdown.
        App.Player.Dispose();
        _trayIconService?.Dispose();
        _trayIconService = null;
        AppWindow.Hide();
        if (!_libraryLoadFailed)
        {
            try
            {
                using var saveTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await App.Library.SaveForShutdownAsync(saveTimeout.Token);
            }
            catch (Exception exception)
            {
                // The final snapshot is best-effort. A busy library or failed
                // disk write must never block closing or show an error dialog.
                try
                {
                    File.AppendAllText(
                        Path.Combine(App.Library.DataDirectory, "errors.log"),
                        $"{DateTimeOffset.Now:O} shutdown save skipped: {exception.GetType().Name}: {exception.Message}{Environment.NewLine}");
                }
                catch
                {
                }
            }
        }

        CompleteShutdown();
    }

    private void CompleteShutdown()
    {
        App.DisposePlugins();
        App.Plugins.PluginsChanged -= UpdateExtensionBackdrop;
        App.Plugins.PluginsChanged -= UpdateCompoundBadge;
        App.Plugins.AppearanceChanged -= UpdateExtensionBackdrop;
        _backgroundRequest++;
        App.Player.PropertyChanged -= Player_PropertyChanged;
        App.Player.PlaybackError -= Player_PlaybackError;
        App.Player.Dispose();
        _trayIconService?.Dispose();
        _trayIconService = null;
        if (_windowHandle != IntPtr.Zero && _windowSubclassProc is not null)
        {
            RemoveWindowSubclass(_windowHandle, _windowSubclassProc, UIntPtr.Zero);
        }

        _allowClose = true;
        _isSavingOnClose = false;
        Close();
    }

    private void Navigate(Type pageType, object? parameter = null)
    {
        if (parameter == null && ContentFrame.Content?.GetType() == pageType)
        {
            if (ContentFrame.Content is SearchPage search) search.FocusSearch();
            return;
        }
        NavigationTransitionInfo transition = Motion.Enabled && parameter != null
            ? new SlideNavigationTransitionInfo { Effect = SlideNavigationTransitionEffect.FromRight }
            : new SuppressNavigationTransitionInfo();
        ContentFrame.Navigate(pageType, parameter, transition);
    }

    private void GoBack()
    {
        if (ContentFrame.CanGoBack)
        {
            ContentFrame.GoBack();
            return;
        }

        Navigate(typeof(LibraryPage));
    }

    private Storyboard? _pageReveal;
    private Storyboard? _barReveal;

    private void ContentFrame_Navigated(object sender, NavigationEventArgs e)
    {
        _ = InitializeApplicationServicesAsync();
        _pageReveal?.Stop();
        if (e.Parameter == null && e.NavigationMode == NavigationMode.New && ContentFrame.IsLoaded)
            _pageReveal = Motion.Reveal(ContentFrame, 8, 175);
        SyncNavigationSelection(e.SourcePageType);
        if (e.Content is not NowPlayingPage)
        {
            ExitFullscreen();
        }

        UpdatePlayerBarVisibility();
        switch (e.Content)
        {
            case HomePage homePage:
                homePage.ShowLibraryRequested += (_, _) => SelectNavigationItem("library");
                homePage.ShowFavoritesRequested += (_, _) => SelectNavigationItem("favorites");
                homePage.ShowPlaylistsRequested += (_, _) => SelectNavigationItem("playlists");
                homePage.PlaylistRequested += (_, playlistId) => Navigate(typeof(PlaylistPage), playlistId);
                break;
            case RecentPage recentPage:
                recentPage.ShowLibraryRequested += (_, _) => SelectNavigationItem("library");
                break;
            case NowPlayingPage nowPlayingPage:
                nowPlayingPage.ShowLibraryRequested += (_, _) => SelectNavigationItem("library");
                break;
            case PlaylistsPage playlistsPage:
                playlistsPage.PlaylistOpened += (_, playlist) => Navigate(typeof(PlaylistPage), playlist.Id);
                break;
            case PlaylistPage playlistPage:
                playlistPage.BackRequested += (_, _) => Navigate(typeof(PlaylistsPage));
                playlistPage.PlaylistDeleted += (_, _) => Navigate(typeof(PlaylistsPage));
                break;
            case ArtistPage artistPage:
                artistPage.BackRequested += (_, _) => GoBack();
                artistPage.AlbumRequested += (_, album) => Navigate(typeof(AlbumPage), album);
                break;
            case AlbumPage albumPage:
                albumPage.BackRequested += (_, _) => GoBack();
                break;
        }
    }

    public void ShowMainWindow()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
        {
            presenter.Restore();
        }

        Activate();
    }

    public void ShowNowPlaying()
    {
        ShowMainWindow();
        SelectNavigationItem("nowplaying");
    }

    public void ShowSettings()
    {
        ShowMainWindow();
        Nav.SelectedItem = Nav.SettingsItem;
        Navigate(typeof(SettingsPage));
    }

    public void ShowLyricsEffectSettings()
    {
        Navigate(typeof(SettingsPage));
        if (ContentFrame.Content is SettingsPage settingsPage)
        {
            settingsPage.SelectSection("lyricsfx");
        }
    }

    private void SelectNavigationItem(string tag)
    {
        var item = Nav.MenuItems.Concat(Nav.FooterMenuItems).OfType<NavigationViewItem>()
            .FirstOrDefault(candidate => Equals(candidate.Tag, tag));
        if (item is not null)
        {
            Nav.SelectedItem = item;
        }

        NavigateToTag(tag);
    }

    private void Nav_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.IsSettingsInvoked)
        {
            Navigate(typeof(SettingsPage));
            return;
        }

        if (args.InvokedItemContainer is NavigationViewItem { Tag: string tag })
        {
            NavigateToTag(tag);
        }
    }

    private void SyncNavigationSelection(Type pageType)
    {
        if (pageType == typeof(SettingsPage))
        {
            if (!ReferenceEquals(Nav.SelectedItem, Nav.SettingsItem))
            {
                Nav.SelectedItem = Nav.SettingsItem;
            }

            return;
        }

        var tag = pageType == typeof(HomePage) ? "home"
            : pageType == typeof(SearchPage) ? "search"
            : pageType == typeof(LibraryPage) || pageType == typeof(ArtistPage) || pageType == typeof(AlbumPage) ? "library"
            : pageType == typeof(FavoritesPage) ? "favorites"
            : pageType == typeof(RecentPage) ? "recent"
            : pageType == typeof(NowPlayingPage) ? "nowplaying"
            : pageType == typeof(PlaylistsPage) || pageType == typeof(PlaylistPage) ? "playlists"
            : pageType == typeof(PluginsPage) ? "plugins"
            : null;
        if (tag is null)
        {
            return;
        }

        var item = Nav.MenuItems.Concat(Nav.FooterMenuItems).OfType<NavigationViewItem>()
            .FirstOrDefault(candidate => Equals(candidate.Tag, tag));
        if (item is not null && !ReferenceEquals(Nav.SelectedItem, item))
        {
            Nav.SelectedItem = item;
        }
    }

    private void NavigateToTag(string tag)
    {
        switch (tag)
        {
            case "home":
                Navigate(typeof(HomePage));
                break;
            case "recent":
                Navigate(typeof(RecentPage));
                break;
            case "search":
                Navigate(typeof(SearchPage));
                break;
            case "library":
                Navigate(typeof(LibraryPage));
                break;
            case "favorites":
                Navigate(typeof(FavoritesPage));
                break;
            case "nowplaying":
                Navigate(typeof(NowPlayingPage));
                break;
            case "playlists":
                Navigate(typeof(PlaylistsPage));
                break;
            case "plugins":
                Navigate(typeof(PluginsPage));
                break;
        }
    }

    private async void Player_PlaybackError(object? sender, string message)
    {
        if (_playbackErrorDialogVisible || RootGrid.XamlRoot is null)
        {
            return;
        }

        _playbackErrorDialogVisible = true;
        try
        {
            var dialog = new ContentDialog
            {
                RequestedTheme = RootGrid.ActualTheme,
                XamlRoot = RootGrid.XamlRoot,
                Title = Loc.Get("Code_MainWindow_CannotPlayTitle"),
                Content = string.IsNullOrWhiteSpace(message) ? Loc.Get("Code_MainWindow_CannotOpenAudioFile") : message,
                CloseButtonText = Loc.Get("Code_Common_OK")
            };
            await dialog.ShowAsync();
        }
        catch
        {
            // A second dialog cannot be shown concurrently. The playback
            // error is already reflected by the stopped playback state.
        }
        finally
        {
            _playbackErrorDialogVisible = false;
        }
    }

    private delegate IntPtr SubclassProc(
        IntPtr hWnd,
        uint message,
        UIntPtr wParam,
        IntPtr lParam,
        UIntPtr idSubclass,
        UIntPtr refData);

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public WindowRect Monitor;
        public WindowRect WorkArea;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public Point Reserved;
        public Point MaxSize;
        public Point MaxPosition;
        public Point MinTrackSize;
        public Point MaxTrackSize;
    }

    [DllImport("comctl32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(
        IntPtr hWnd,
        SubclassProc subclassProc,
        UIntPtr idSubclass,
        UIntPtr refData);

    [DllImport("comctl32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveWindowSubclass(
        IntPtr hWnd,
        SubclassProc subclassProc,
        UIntPtr idSubclass);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(
        IntPtr hWnd,
        uint message,
        UIntPtr wParam,
        IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
