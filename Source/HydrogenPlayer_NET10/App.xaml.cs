using HydrogenPlayer.Helpers;
using HydrogenPlayer.Models;
using HydrogenPlayer.Plugins;
using HydrogenPlayer.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.UI.ViewManagement;
using Microsoft.Windows.Globalization;

namespace HydrogenPlayer;

public partial class App : Application
{
    private readonly UISettings _systemSettings = new();
    private readonly DispatcherQueue _dispatcherQueue = DispatcherQueue.GetForCurrentThread();
    private AppThemeMode _currentThemeMode = AppThemeMode.Light;

    public static Window? MainWindow { get; set; }
    public static MusicLibraryService Library { get; private set; } = null!;
    public static PlaybackService Player { get; private set; } = null!;
    public static LyricsService Lyrics { get; private set; } = null!;
    public static PluginManager Plugins { get; private set; } = null!;

    public App()
    {
        var startupRepository = new LibraryRepository();
        ApplyLanguage(startupRepository.ReadLanguageSync());
        InitializeComponent();
        _systemSettings.ColorValuesChanged += OnSystemColorsChanged;
        Library = new MusicLibraryService();
        Player = new PlaybackService(Library);
        Lyrics = new LyricsService(Library);
        Plugins = new PluginManager(Library, Player);
        Library.MaintenanceFailed += OnMaintenanceFailed;
        UnhandledException += OnUnhandledException;
        ApplyTheme(AppThemeMode.System);
    }

    private void OnMaintenanceFailed(object? sender, Exception exception)
    {
        try
        {
            Directory.CreateDirectory(Library.DataDirectory);
            File.AppendAllText(
                Path.Combine(Library.DataDirectory, "errors.log"),
                $"{DateTimeOffset.Now:O} maintenance {exception}{Environment.NewLine}");
        }
        catch
        {
        }
    }

    private async void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        try
        {
            Directory.CreateDirectory(Library.DataDirectory);
            File.AppendAllText(
                Path.Combine(Library.DataDirectory, "errors.log"),
                $"{DateTimeOffset.Now:O} {e.Exception}{Environment.NewLine}");
        }
        catch
        {
        }

        if (MainWindow?.Content is UIElement root)
        {
            try
            {
                var dialog = new ContentDialog
                {
                    RequestedTheme = (root as FrameworkElement)?.ActualTheme ?? ElementTheme.Default,
                    XamlRoot = root.XamlRoot,
                    Title = Loc.Get("Code_App_UnhandledExceptionTitle"),
                    Content = e.Exception.Message,
                    CloseButtonText = Loc.Get("Code_Common_OK")
                };
                await dialog.ShowAsync();
            }
            catch
            {
            }
        }
    }

    public static Windows.UI.Color GetSystemAccentColor()
    {
        return Current is App app
            ? app._systemSettings.GetColorValue(UIColorType.Accent)
            : Windows.UI.Color.FromArgb(255, 0, 120, 212);
    }

    public static void ApplyAppearance()
    {
        if (MainWindow is MainWindow mainWindow)
        {
            mainWindow.ApplyAppearance();
        }
    }

    public static void ApplyTheme(AppThemeMode mode)
    {
        if (Current is not App app)
        {
            return;
        }

        app._currentThemeMode = mode;

        var actualTheme = mode switch
        {
            AppThemeMode.Light => ApplicationTheme.Light,
            AppThemeMode.Dark => ApplicationTheme.Dark,
            _ => app.GetSystemTheme()
        };
        if (MainWindow is MainWindow mainWindow)
        {
            mainWindow.SetTheme(actualTheme);
        }
        else
        {
            app.RequestedTheme = actualTheme;
        }
    }

    private ApplicationTheme GetSystemTheme()
    {
        var color = _systemSettings.GetColorValue(UIColorType.Background);
        return color.R + color.G + color.B > 382 ? ApplicationTheme.Light : ApplicationTheme.Dark;
    }

    private void OnSystemColorsChanged(UISettings sender, object args)
    {
        _dispatcherQueue.TryEnqueue(() =>
        {
            if (_currentThemeMode == AppThemeMode.System)
            {
                var actualTheme = GetSystemTheme();
                if (MainWindow is MainWindow mainWindow)
                {
                    mainWindow.SetTheme(actualTheme);
                }
                else
                {
                    RequestedTheme = actualTheme;
                }
            }
            else
            {
                ApplyAppearance();
            }
        });
    }

    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal static void WindowReady() => ((App)Current)._ready.TrySetResult();

    public static void DisposePlugins() => Plugins.Dispose();

    private async void OpenAudio(string? file)
    {
        await _ready.Task;
        var window = (MainWindow)MainWindow!;
        window.ShowMainWindow();
        if (string.IsNullOrWhiteSpace(file) || !File.Exists(file) ||
            !MusicLibraryService.SupportedExtensions.Contains(Path.GetExtension(file))) return;
        try
        {
            file = Path.GetFullPath(file);
            Track? FindTrack() => Library.State.Tracks.FirstOrDefault(t =>
                string.Equals(t.FilePath, file, StringComparison.OrdinalIgnoreCase));
            var track = FindTrack();
            if (track == null)
            {
                await Library.ImportPathsAsync(new[] { file });
                track = FindTrack();
            }
            if (track != null) Player.PlayTrack(track);
        }
        catch (Exception ex)
        {
            OnMaintenanceFailed(this, ex);
        }
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        var current = Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent();
        current.Activated += (_, activation) =>
        {
            var arguments = (activation.Data as Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs)?.Arguments.Trim() ?? "";
            // Unpackaged activations can include the executable before the quoted file.
            var path = arguments.Trim('"');
            if (arguments.EndsWith('"') && arguments.Length > 1)
            {
                var start = arguments.LastIndexOf('"', arguments.Length - 2);
                if (start >= 0) path = arguments[(start + 1)..^1];
            }
            else if (Environment.ProcessPath is string exe && path.StartsWith(exe, StringComparison.OrdinalIgnoreCase))
            {
                path = path[exe.Length..].TrimStart('"', ' ');
            }
            _dispatcherQueue.TryEnqueue(() => OpenAudio(path));
        };
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(Library.DataDirectory).ToUpperInvariant())));
        var owner = Microsoft.Windows.AppLifecycle.AppInstance.FindOrRegisterForKey(key);
        if (!owner.IsCurrent)
        {
            try { await owner.RedirectActivationToAsync(current.GetActivatedEventArgs()); }
            finally { Exit(); }
            return;
        }

        MainWindow = new MainWindow();
        Plugins.Initialize();
        if (Environment.GetCommandLineArgs() is [_, var file]) OpenAudio(file);
        MainWindow.Activate();
    }

    private static void ApplyLanguage(string? language)
    {
        if (language is "zh-CN" or "en-US")
        {
            ApplicationLanguages.PrimaryLanguageOverride = language;
        }
    }
}
