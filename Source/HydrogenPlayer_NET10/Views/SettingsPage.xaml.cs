using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using HydrogenPlayer.Helpers;
using HydrogenPlayer.Models;
using HydrogenPlayer.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using WinRT.Interop;

namespace HydrogenPlayer.Views;

public sealed partial class SettingsPage : Page
{
    private static readonly string[] WindowsAccentColors =
    {
        "#FFC300", "#FF8C00", "#F7630C", "#CA5010", "#DA3B01", "#EF6950", "#D13438", "#FF4343",
        "#E81123", "#EA3E8C", "#C239B3", "#9A4DCC", "#8764B8", "#744DA9", "#5C2D91", "#0063B1",
        "#8E8CD8", "#6976D8", "#5B67C8", "#4A55B8", "#3C46A5", "#2D3C91", "#0067C0", "#0078D4",
        "#0099BC", "#00B7C3", "#00CC6A", "#107C10", "#498205", "#647687", "#7A7574", "#4C4A48",
        "#A0A0A0", "#808080", "#5A5A5A", "#333333", "#1B1B1B", "#6B5B4B", "#8B6F47", "#B08D57"
    };

    private static readonly double[][] EqPresets =
    {
        new[] { 0.0, 0.0, 0.0, 0.0, 0.0 },
        new[] { -2.0, 3.0, 5.0, 2.0, -1.0 },
        new[] { 5.0, 2.0, -2.0, 1.0, 4.0 },
        new[] { 3.0, 1.0, -1.0, 2.0, 3.0 },
        new[] { 8.0, 5.0, 0.0, -3.0, -5.0 }
    };

    private readonly MusicLibraryService _library = App.Library;
    private bool _isPageReady;
    private bool _updatingTheme;
    private bool _updatingLanguage;
    private bool _updatingBackdrop;
    private bool _updatingAccent;
    private bool _refreshingAccentSwatches;
    private bool _refreshingLyricsColors;
    private bool _updatingTrayIcon;
    private bool _updatingLyricsEffects;
    private bool _updatingEq;
    private Storyboard? _panelTransitionStoryboard;
    private TonePlayer? _tonePlayer;

    public ObservableCollection<AccentSwatch> RecentAccentSwatches { get; } = new();
    public ObservableCollection<AccentSwatch> WindowsAccentSwatches { get; } = new();
    public ObservableCollection<AccentSwatch> RecentLyricsColorSwatches { get; } = new();
    public ObservableCollection<AccentSwatch> LyricsColorSwatches { get; } = new();

    public SettingsPage()
    {
        InitializeComponent();
        CustomColorFlyout.Closed += (_, _) => RefreshAccentSwatches();
        foreach (var hex in WindowsAccentColors)
        {
            WindowsAccentSwatches.Add(new AccentSwatch(hex));
            LyricsColorSwatches.Add(new AccentSwatch(hex));
        }

        _isPageReady = true;
        ShowSettingsPanel("files");
    }

    private void SettingsNav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs e)
    {
        if (!_isPageReady)
        {
            return;
        }

        if (e.SelectedItem is NavigationViewItem item && item.Tag is string tag)
        {
            ShowSettingsPanel(tag);
        }
    }

    private void ShowSettingsPanel(string tag)
    {
        var (target, titleKey) = tag switch
        {
            "files" => (FilesPanel, "SettingsPage_NavigationViewItem_1.Content"),
            "appearance" => (AppearancePanel, "SettingsPage_NavigationViewItem_2.Content"),
            "audio" => (AudioPanel, "SettingsPage_NavigationViewItem_3.Content"),
            "lyricsfx" => (LyricsEffectsPanel, "SettingsPage_NavigationViewItem_4.Content"),
            "about" => (AboutPanel, "SettingsPage_NavigationViewItem_5.Content"),
            "keys" => (KeysPanel, "Xaml_SettingsPage_ShortcutsNavigationItem_Content"),
            _ => ((StackPanel?)null, string.Empty)
        };
        if (target is null)
        {
            return;
        }

        SettingsSectionTitle.Text = Loc.Get(titleKey);
        if (target.Visibility == Visibility.Visible)
        {
            return;
        }

        _panelTransitionStoryboard?.Stop();
        foreach (var panel in new StackPanel[] { FilesPanel, AppearancePanel, AudioPanel, LyricsEffectsPanel, KeysPanel, AboutPanel })
        {
            panel.Visibility = ReferenceEquals(panel, target) ? Visibility.Visible : Visibility.Collapsed;
        }

        SettingsScrollViewer.ChangeView(null, 0, null, disableAnimation: true);
        _panelTransitionStoryboard = Motion.Reveal(target, 7, 160);
    }

    public void SelectSection(string tag)
    {
        var item = SettingsNav.MenuItems.OfType<NavigationViewItem>()
            .FirstOrDefault(candidate => Equals(candidate.Tag, tag));
        if (item is not null)
        {
            SettingsNav.SelectedItem = item;
        }

        ShowSettingsPanel(tag);
    }

    private void DefaultMusic_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            DefaultPlayer.Register();
            RefreshFormats();
            DefaultMusicError.Text = Loc.Get("Code_SettingsPage_DefaultMusicRegistered");
        }
        catch (Exception ex) { DefaultMusicError.Text = ex.Message; }
        DefaultMusicError.Visibility = Visibility.Visible;
    }

    private void DefaultMusicUnregister_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            DefaultPlayer.Unregister();
            RefreshFormats();
            DefaultMusicError.Text = Loc.Get("Code_SettingsPage_DefaultMusicUnregistered");
        }
        catch (Exception ex) { DefaultMusicError.Text = ex.Message; }
        DefaultMusicError.Visibility = Visibility.Visible;
    }

    private void RefreshFormats_Click(object sender, RoutedEventArgs e) => RefreshFormats();

    private void RefreshFormats()
    {
        var formats = MusicLibraryService.SupportedExtensions.Order().ToArray();
        var selected = formats.Where(DefaultPlayer.IsDefault).ToArray();
        FormatSummary.Text = Loc.Format("Code_SettingsPage_DefaultFormatsSummary", selected.Length, formats.Length);
        FormatDetails.Text = (selected.Length > 0 ? Loc.Format("Code_SettingsPage_AssociatedFormats", string.Join("   ", selected)) + "\n" : "") +
            (selected.Length < formats.Length ? Loc.Format("Code_SettingsPage_OtherFormats", string.Join("   ", formats.Except(selected))) : "");
    }

    private async void OpenDefaults_Click(object sender, RoutedEventArgs e)
    {
        DefaultMusicError.Visibility = Visibility.Collapsed;
        try
        {

            if (!await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:defaultapps?registeredAppUser=Hydrogen%20Player")))
                await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:defaultapps"));
        }
        catch (Exception ex)
        {
            DefaultMusicError.Text = ex.Message;
            DefaultMusicError.Visibility = Visibility.Visible;
        }
    }

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        _library.LibraryChanged += Library_LibraryChanged;

        try
        {
            await _library.InitializeAsync();
            RefreshStats();
            RenderKeys();
            RefreshFormats();
        }
        catch (CorruptLibraryException)
        {
            // MainWindow owns the backup/recovery dialog.
        }
    }

    private void Page_Unloaded(object sender, RoutedEventArgs e)
    {
        _panelTransitionStoryboard?.Stop();
        _library.LibraryChanged -= Library_LibraryChanged;
        _tonePlayer?.Dispose();
        _tonePlayer = null;
    }

    private void Library_LibraryChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(RefreshStats);

    private void RefreshStats()
    {
        LibraryStatsText.Text = Loc.Format("Code_SettingsPage_LibraryStats", _library.State.Tracks.Count, _library.State.Playlists.Count);
        DataPathText.Text = _library.DataDirectory;
        FoldersList.ItemsSource = _library.State.Folders.ToList();
        FolderEmptyText.Visibility = _library.State.Folders.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        _updatingTheme = true;
        var themeIndex = _library.State.Settings.Theme switch
        {
            AppThemeMode.Light => 1,
            AppThemeMode.Dark => 2,
            _ => 0
        };
        ThemeComboBox.SelectedIndex = themeIndex;
        _updatingTheme = false;

        SyncLanguage();

        _updatingBackdrop = true;
        BackdropComboBox.SelectedIndex = _library.State.Settings.Backdrop switch
        {
            WindowBackdropMode.Acrylic => 1,
            WindowBackdropMode.Blur => 2,
            WindowBackdropMode.Mica => 3,
            _ => 0
        };
        _updatingBackdrop = false;

        _updatingTrayIcon = true;
        TrayIconToggle.IsOn = _library.State.Settings.ShowTrayIcon;
        _updatingTrayIcon = false;

        RefreshAccentSwatches();
        RefreshLyricsEffectSettings();
        RefreshSynthSettings();
    }

    private void ThemeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isPageReady || _updatingTheme || sender is not ComboBox combo || combo.SelectedItem is not ComboBoxItem item)
        {
            return;
        }

        var theme = item.Tag switch
        {
            "Light" => AppThemeMode.Light,
            "Dark" => AppThemeMode.Dark,
            _ => AppThemeMode.System
        };
        _library.State.Settings.Theme = theme;
        App.ApplyTheme(theme);
        _library.SaveInBackground();
    }

    private void SyncLanguage()
    {
        _updatingLanguage = true;
        LanguageComboBox.SelectedIndex = _library.State.Settings.Language switch
        {
            "zh-CN" => 1, "en-US" => 2, _ => 0
        };
        _updatingLanguage = false;
    }

    private async void LanguageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isPageReady || _updatingLanguage || sender is not ComboBox combo || combo.SelectedItem is not ComboBoxItem item)
        {
            return;
        }

        var language = (item.Tag as string) switch
        {
            "zh-CN" => "zh-CN",
            "en-US" => "en-US",
            _ => string.Empty
        };
        if (string.Equals(_library.State.Settings.Language, language, StringComparison.Ordinal))
        {
            return;
        }

        var restart = new ContentDialog
        {
            RequestedTheme = ActualTheme,
            XamlRoot = XamlRoot,
            Title = Loc.Get("Code_SettingsPage_LanguageRestartTitle"),
            Content = Loc.Get("Code_SettingsPage_LanguageRestartContent"),
            PrimaryButtonText = Loc.Get("Code_SettingsPage_LanguageRestartNow"),
            CloseButtonText = Loc.Get("Code_Common_Cancel")
        };
        if (await restart.ShowAsync() != ContentDialogResult.Primary)
        {
            SyncLanguage();
            return;
        }

        var previous = _library.State.Settings.Language;
        _library.State.Settings.Language = language;
        try
        {
            await _library.SaveAsync();
        }
        catch (Exception exception)
        {
            _library.State.Settings.Language = previous;
            SyncLanguage();
            var error = new ContentDialog
            {
                RequestedTheme = ActualTheme,
                XamlRoot = XamlRoot,
                Title = Loc.Get("Code_App_UnhandledExceptionTitle"),
                Content = exception.Message,
                CloseButtonText = Loc.Get("Code_Common_OK")
            };
            await error.ShowAsync();
            return;
        }

        RestartApplication();
    }

    private static void RestartApplication()
    {
        App.DisposePlugins();
        Microsoft.Windows.AppLifecycle.AppInstance.Restart(string.Empty);
        Application.Current.Exit();
    }

    private void BackdropComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isPageReady || _updatingBackdrop || BackdropComboBox.SelectedItem is not ComboBoxItem item)
        {
            return;
        }

        _library.State.Settings.Backdrop = item.Tag switch
        {
            "Acrylic" => WindowBackdropMode.Acrylic,
            "Blur" => WindowBackdropMode.Blur,
            "Mica" => WindowBackdropMode.Mica,
            _ => WindowBackdropMode.None
        };
        App.ApplyAppearance();
        _library.SaveInBackground();
    }

    private void TrayIconToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_isPageReady || _updatingTrayIcon)
        {
            return;
        }

        var showTrayIcon = TrayIconToggle.IsOn;
        _library.State.Settings.ShowTrayIcon = showTrayIcon;
        if (App.MainWindow is MainWindow mainWindow)
        {
            mainWindow.SetTrayIconEnabled(showTrayIcon);
        }

        _library.SaveInBackground();
    }

    private void RefreshAccentSwatches()
    {
        var settings = _library.State.Settings;
        settings.RecentAccentColors ??= new();
        var systemAccent = App.GetSystemAccentColor();
        var currentHex = string.IsNullOrWhiteSpace(settings.AccentColor)
            ? AccentColorHelper.ToHex(systemAccent)
            : settings.AccentColor.ToUpperInvariant();

        _refreshingAccentSwatches = true;
        RecentAccentSwatches.Clear();
        foreach (var hex in settings.RecentAccentColors
                     .Where(hex => !string.IsNullOrWhiteSpace(hex))
                     .Distinct(StringComparer.OrdinalIgnoreCase)
                     .Take(5))
        {
            RecentAccentSwatches.Add(new AccentSwatch(hex));
        }

        RecentAccentHeading.Visibility = RecentAccentSwatches.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        RecentAccentRepeater.Visibility = RecentAccentSwatches.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        foreach (var swatch in RecentAccentSwatches.Concat(WindowsAccentSwatches))
        {
            swatch.IsSelected = string.Equals(swatch.Hex, currentHex, StringComparison.OrdinalIgnoreCase);
        }

        CustomColorPreview.Background = new SolidColorBrush(AccentColorHelper.Parse(currentHex, systemAccent));
        if (CustomColorPicker is not null)
        {
            _updatingAccent = true;
            CustomColorPicker.Color = AccentColorHelper.Parse(currentHex, systemAccent);
            _updatingAccent = false;
        }

        _refreshingAccentSwatches = false;
    }

    private void AccentSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (!_refreshingAccentSwatches && sender is Button { DataContext: AccentSwatch swatch })
        {
            SelectAccentColor(swatch.Hex);
        }
    }

    private void CustomColorFlyout_Opening(object sender, object e)
    {
        var settings = _library.State.Settings;
        var systemAccent = App.GetSystemAccentColor();
        var currentColor = string.IsNullOrWhiteSpace(settings.AccentColor)
            ? systemAccent
            : AccentColorHelper.Parse(settings.AccentColor, systemAccent);
        _updatingAccent = true;
        CustomColorPicker.Color = currentColor;
        CustomColorPreview.Background = new SolidColorBrush(currentColor);
        _updatingAccent = false;
    }

    private void CustomColorPicker_ColorChanged(object sender, ColorChangedEventArgs e)
    {
        if (!_isPageReady || _updatingAccent || _refreshingAccentSwatches)
        {
            return;
        }

        // Dragging is only a preview. Do not mutate RecentAccentColors or
        // enqueue a full library save for every intermediate picker value.
        CustomColorPreview.Background = new SolidColorBrush(e.NewColor);
    }

    private void CustomColorDone_Click(object sender, RoutedEventArgs e)
    {
        var finalColor = CustomColorPicker.Color;
        CustomColorFlyout.Hide();
        SelectAccentColor(AccentColorHelper.ToHex(finalColor));
    }

    private void SelectAccentColor(string hex)
    {
        var settings = _library.State.Settings;
        settings.RecentAccentColors ??= new();
        var normalizedHex = hex.ToUpperInvariant();
        settings.AccentColor = normalizedHex;
        settings.RecentAccentColors.RemoveAll(color => string.Equals(color, normalizedHex, StringComparison.OrdinalIgnoreCase));
        settings.RecentAccentColors.Insert(0, normalizedHex);
        while (settings.RecentAccentColors.Count > 5)
        {
            settings.RecentAccentColors.RemoveAt(settings.RecentAccentColors.Count - 1);
        }

        RefreshAccentSwatches();
        App.ApplyAppearance();
        _library.SaveInBackground();
    }

    private void SystemAccentButton_Click(object sender, RoutedEventArgs e)
    {
        _library.State.Settings.AccentColor = string.Empty;
        RefreshAccentSwatches();
        App.ApplyAppearance();
        _library.SaveInBackground();
    }

    private void RefreshLyricsEffectSettings()
    {
        var settings = _library.State.Settings;
        _updatingLyricsEffects = true;
        LyricsFontSizeSlider.Value = Math.Clamp(settings.LyricsFontSize, 16, 56);
        LyricsLineSpacingSlider.Value = Math.Clamp(settings.LyricsLineSpacing, 0, 48);
        LyricsKaraokeToggle.IsOn = settings.LyricsKaraoke;
        LyricsCurrentLineScaleToggle.IsOn = settings.LyricsCurrentLineScale;
        LyricsDimSurroundingToggle.IsOn = settings.LyricsDimSurrounding;
        LyricsShowTranslationToggle.IsOn = settings.LyricsShowTranslation;
        LyricsShowTranslationLabelToggle.IsOn = settings.LyricsShowTranslationLabel;
        LyricsFontWeightSlider.Value = Math.Clamp(settings.LyricsFontWeight, 100, 900);
        LyricsHorizontalOffsetSlider.Value = Math.Clamp(settings.LyricsHorizontalOffset, 0, 200);
        LyricsActiveLinePositionSlider.Value = Math.Clamp(settings.LyricsActiveLinePosition, 0.1, 0.9);
        LyricsOffsetSlider.Value = Math.Clamp(settings.LyricsOffsetMs, -5000, 5000);
        RefreshLyricsColorSwatches();
        SelectComboTag(LyricsFontComboBox, settings.LyricsFontFamily);
        SelectComboTag(LyricsAlignmentComboBox, settings.LyricsAlignment.ToString());
        SelectComboTag(LyricsTransitionComboBox, settings.LyricsTransition.ToString());
        SelectComboTag(LyricsBackgroundComboBox, settings.LyricsBackground.ToString());
        _updatingLyricsEffects = false;
    }

    private static void SelectComboTag(ComboBox comboBox, string tag)
    {
        comboBox.SelectedItem = comboBox.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(item => Equals(item.Tag, tag));
    }

    private void LyricsFontSizeSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (!_isPageReady || _updatingLyricsEffects)
        {
            return;
        }

        _library.State.Settings.LyricsFontSize = e.NewValue;
        SaveLyricsEffects();
    }

    private void LyricsLineSpacingSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (!_isPageReady || _updatingLyricsEffects)
        {
            return;
        }

        _library.State.Settings.LyricsLineSpacing = e.NewValue;
        SaveLyricsEffects();
    }

    private void ResetLyricsStyle_Click(object sender, RoutedEventArgs e)
    {
        var settings = _library.State.Settings;
        settings.LyricsFontSize = 24;
        settings.LyricsLineSpacing = 20;
        settings.LyricsKaraoke = true;
        settings.LyricsCurrentLineScale = true;
        settings.LyricsDimSurrounding = true;
        settings.LyricsShowTranslation = true;
        settings.LyricsShowTranslationLabel = false;
        settings.LyricsFontWeight = 600;
        settings.LyricsHorizontalOffset = 0;
        settings.LyricsActiveLinePosition = 0.25;
        settings.LyricsOffsetMs = 0;
        settings.LyricsFontColor = "#FFFFFF";
        settings.LyricsFontFamily = "Microsoft YaHei UI";
        settings.LyricsAlignment = LyricAlignment.Left;
        settings.LyricsTransition = LyricTransition.Fade;
        settings.LyricsBackground = LyricBackground.Cover;
        RefreshLyricsEffectSettings();
        SaveLyricsEffects();
    }

    private void LyricsToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_isPageReady || _updatingLyricsEffects)
        {
            return;
        }

        if (ReferenceEquals(sender, LyricsKaraokeToggle))
        {
            _library.State.Settings.LyricsKaraoke = LyricsKaraokeToggle.IsOn;
        }
        else if (ReferenceEquals(sender, LyricsCurrentLineScaleToggle))
        {
            _library.State.Settings.LyricsCurrentLineScale = LyricsCurrentLineScaleToggle.IsOn;
        }
        else if (ReferenceEquals(sender, LyricsDimSurroundingToggle))
        {
            _library.State.Settings.LyricsDimSurrounding = LyricsDimSurroundingToggle.IsOn;
        }
        else if (ReferenceEquals(sender, LyricsShowTranslationToggle))
        {
            _library.State.Settings.LyricsShowTranslation = LyricsShowTranslationToggle.IsOn;
        }
        else if (ReferenceEquals(sender, LyricsShowTranslationLabelToggle))
        {
            _library.State.Settings.LyricsShowTranslationLabel = LyricsShowTranslationLabelToggle.IsOn;
        }

        SaveLyricsEffects();
    }

    private void LyricsNumericSetting_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (!_isPageReady || _updatingLyricsEffects)
        {
            return;
        }

        var settings = _library.State.Settings;
        if (ReferenceEquals(sender, LyricsFontWeightSlider))
        {
            settings.LyricsFontWeight = (int)Math.Round(e.NewValue / 100) * 100;
        }
        else if (ReferenceEquals(sender, LyricsHorizontalOffsetSlider))
        {
            settings.LyricsHorizontalOffset = e.NewValue;
        }
        else if (ReferenceEquals(sender, LyricsActiveLinePositionSlider))
        {
            settings.LyricsActiveLinePosition = e.NewValue;
        }
        else if (ReferenceEquals(sender, LyricsOffsetSlider))
        {
            settings.LyricsOffsetMs = (int)Math.Round(e.NewValue / 100) * 100;
        }

        SaveLyricsEffects();
    }

    private void RefreshLyricsColorSwatches()
    {
        var settings = _library.State.Settings;
        settings.RecentLyricsColors ??= new();
        var currentHex = string.IsNullOrWhiteSpace(settings.LyricsFontColor)
            ? "#FFFFFF"
            : settings.LyricsFontColor.ToUpperInvariant();

        _refreshingLyricsColors = true;
        RecentLyricsColorSwatches.Clear();
        foreach (var hex in settings.RecentLyricsColors
                     .Where(hex => !string.IsNullOrWhiteSpace(hex))
                     .Distinct(StringComparer.OrdinalIgnoreCase)
                     .Take(5))
        {
            RecentLyricsColorSwatches.Add(new AccentSwatch(hex));
        }

        RecentLyricsColorHeading.Visibility = RecentLyricsColorSwatches.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        RecentLyricsColorRepeater.Visibility = RecentLyricsColorSwatches.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        foreach (var swatch in RecentLyricsColorSwatches.Concat(LyricsColorSwatches))
        {
            swatch.IsSelected = string.Equals(swatch.Hex, currentHex, StringComparison.OrdinalIgnoreCase);
        }

        _refreshingLyricsColors = false;
    }

    private void LyricsColorSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (!_refreshingLyricsColors && sender is Button { DataContext: AccentSwatch swatch })
        {
            SelectLyricsColor(swatch.Hex);
        }
    }

    private void SelectLyricsColor(string hex)
    {
        var settings = _library.State.Settings;
        settings.RecentLyricsColors ??= new();
        var normalizedHex = hex.ToUpperInvariant();
        settings.LyricsFontColor = normalizedHex;
        settings.RecentLyricsColors.RemoveAll(color => string.Equals(color, normalizedHex, StringComparison.OrdinalIgnoreCase));
        settings.RecentLyricsColors.Insert(0, normalizedHex);
        while (settings.RecentLyricsColors.Count > 5)
        {
            settings.RecentLyricsColors.RemoveAt(settings.RecentLyricsColors.Count - 1);
        }

        RefreshLyricsColorSwatches();
        SaveLyricsEffects();
    }

    private void LyricsEffectComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isPageReady || _updatingLyricsEffects || sender is not ComboBox combo || combo.SelectedItem is not ComboBoxItem item)
        {
            return;
        }

        var tag = item.Tag as string;
        if (combo == LyricsFontComboBox)
        {
            _library.State.Settings.LyricsFontFamily = tag ?? "Microsoft YaHei UI";
        }
        else if (combo == LyricsAlignmentComboBox)
        {
            if (Enum.TryParse<LyricAlignment>(tag, out var alignment))
            {
                _library.State.Settings.LyricsAlignment = alignment;
            }
        }
        else if (combo == LyricsTransitionComboBox)
        {
            if (Enum.TryParse<LyricTransition>(tag, out var transition))
            {
                _library.State.Settings.LyricsTransition = transition;
            }
        }
        else if (combo == LyricsBackgroundComboBox)
        {
            if (Enum.TryParse<LyricBackground>(tag, out var background))
            {
                _library.State.Settings.LyricsBackground = background;
            }
        }

        SaveLyricsEffects();
    }

    private void SaveLyricsEffects()
    {
        _library.SaveInBackground();
        _library.NotifyLibraryChanged();
    }

    private void RefreshSynthSettings()
    {
        var saved = _library.State.Settings.SynthBandGains ?? Array.Empty<double>();
        var sliders = GetEqSliders();
        _updatingEq = true;
        for (var index = 0; index < sliders.Length; index++)
        {
            sliders[index].Value = index < saved.Length ? Math.Clamp(saved[index], -12, 12) : 0;
        }

        _updatingEq = false;
        UpdateEqTexts();
        var values = sliders.Select(slider => slider.Value).ToArray();
        var presetIndex = Array.FindIndex(EqPresets, preset => preset.SequenceEqual(values));
        EqPresetComboBox.SelectedIndex = presetIndex >= 0 ? presetIndex : EqPresets.Length;
    }

    private void EqPresetComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isPageReady || _updatingEq || EqPresetComboBox.SelectedIndex < 0 || EqPresetComboBox.SelectedIndex >= EqPresets.Length)
        {
            return;
        }

        ApplyEqPreset(EqPresets[EqPresetComboBox.SelectedIndex]);
    }

    private void EqBand_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (!_isPageReady || _updatingEq)
        {
            return;
        }

        UpdateEqTexts();
        EqPresetComboBox.SelectedIndex = EqPresets.Length;
        SaveSynthSettings();
    }

    private void SaveSynthSettings()
    {
        _library.State.Settings.SynthBandGains = GetEqSliders().Select(slider => slider.Value).ToArray();
        _library.SaveInBackground();
    }

    private void ApplyEqPreset(IReadOnlyList<double> values)
    {
        var sliders = GetEqSliders();
        if (sliders.Any(slider => slider is null))
        {
            return;
        }

        _updatingEq = true;
        for (var index = 0; index < sliders.Length; index++)
        {
            sliders[index].Value = values[index];
        }

        _updatingEq = false;
        UpdateEqTexts();
        SaveSynthSettings();
    }

    private void UpdateEqTexts()
    {
        var sliders = GetEqSliders();
        var labels = new[] { EqBand0Text, EqBand1Text, EqBand2Text, EqBand3Text, EqBand4Text };
        if (sliders.Any(slider => slider is null) || labels.Any(label => label is null))
        {
            return;
        }

        for (var index = 0; index < sliders.Length; index++)
        {
            labels[index].Text = $"{sliders[index].Value:+0;-0;0} dB";
        }
    }

    private Slider[] GetEqSliders() => new[]
    {
        EqBand0Slider,
        EqBand1Slider,
        EqBand2Slider,
        EqBand3Slider,
        EqBand4Slider
    };

    private async void SynthNote_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string frequencyText } &&
            double.TryParse(frequencyText, NumberStyles.Float, CultureInfo.InvariantCulture, out var frequency))
        {
            await PlaySynthNoteAsync(frequency);
        }
    }

    private async void SynthPreview_Click(object sender, RoutedEventArgs e)
    {
        await PlaySynthNoteAsync(440);
    }

    private async Task PlaySynthNoteAsync(double frequency)
    {
        var bandGains = GetEqSliders().Select(slider => slider.Value).ToArray();
        _tonePlayer ??= new TonePlayer();
        await _tonePlayer.PlayToneAsync(frequency, 0.35, 0.2, bandGains);
    }

    private async void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var folder = await FileDialogService.PickFolderAsync(
                WindowNative.GetWindowHandle(App.MainWindow),
                Loc.Get("Code_Common_ChooseMusicFolder"));
            if (folder is null)
            {
                return;
            }

            FolderStatusText.Text = Loc.Get("Code_SettingsPage_AddingAndScanningFolder");
            FolderStatusDetails.Visibility = Visibility.Collapsed;
            await _library.AddFolderAsync(folder);
            var errorCount = _library.LastImportErrors.Count;
            FolderStatusText.Text = errorCount > 0
                ? Loc.Format("Code_Import_ImportedWithFailures", errorCount)
                : Loc.Get("Code_SettingsPage_FolderAddedScanComplete");
            ShowImportErrors();
        }
        catch (Exception exception)
        {
            FolderStatusText.Text = Loc.Format("Code_SettingsPage_CannotSelectOrAddFolder", exception.Message);
        }
    }

    private async void RemoveFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: string folderPath })
        {
            return;
        }

        var dialog = new ContentDialog
        {
            RequestedTheme = ActualTheme,
            Title = Loc.Get("Code_SettingsPage_RemoveFolderTitle"),
            Content = Loc.Format("Code_SettingsPage_RemoveFolderContent", folderPath),
            PrimaryButtonText = Loc.Get("Code_Common_Remove"),
            CloseButtonText = Loc.Get("Code_Common_Cancel"),
            XamlRoot = this.XamlRoot
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await _library.RemoveFolderAsync(folderPath);
            FolderStatusText.Text = Loc.Get("Code_SettingsPage_FolderRemoved");
        }
    }

    private async void ScanFolders_Click(object sender, RoutedEventArgs e)
    {
        FolderStatusText.Text = Loc.Get("Code_SettingsPage_ScanningManagedFolders");
        try
        {
            var skippedFolders = await _library.ScanManagedFoldersAsync();
            var errorCount = _library.LastImportErrors.Count;
            FolderStatusText.Text = errorCount > 0
                ? Loc.Format("Code_SettingsPage_ScanCompleteWithFailures", errorCount)
                : skippedFolders > 0
                    ? Loc.Format("Code_SettingsPage_ScanCompleteSkippedFolders", skippedFolders)
                    : Loc.Get("Code_SettingsPage_ScanComplete");
            ShowImportErrors();
        }
        catch (Exception exception)
        {
            FolderStatusText.Text = Loc.Format("Code_Import_ScanFailed", exception.Message);
        }
    }

    private void ShowImportErrors()
    {
        var errors = _library.LastImportErrors;
        FolderStatusDetails.Text = string.Join(Environment.NewLine, errors);
        FolderStatusDetails.Visibility = errors.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void RemoveMissingTracks_Click(object sender, RoutedEventArgs e)
    {
        FolderStatusText.Text = Loc.Get("Code_SettingsPage_RemovingMissingSongs");
        try
        {
            var result = await _library.RemoveMissingTracksAsync();
            FolderStatusText.Text = result.SkippedFolders > 0
                ? Loc.Format("Code_SettingsPage_CleanupSkipped", result.SkippedFolders)
                : result.Removed == 0
                    ? Loc.Get("Code_SettingsPage_CleanupNoMissingSongs")
                    : Loc.Format("Code_SettingsPage_CleanupRemovedSongs", result.Removed);
        }
        catch (Exception exception)
        {
            FolderStatusText.Text = Loc.Format("Code_SettingsPage_CleanupFailed", exception.Message);
        }
    }

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo("explorer.exe", _library.DataDirectory)
        {
            UseShellExecute = true
        });
    }

    private async void ClearLibrary_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            RequestedTheme = ActualTheme,
            Title = Loc.Get("Code_SettingsPage_ClearLibraryTitle"),
            Content = Loc.Get("Code_SettingsPage_ClearLibraryContent"),
            PrimaryButtonText = Loc.Get("Code_Common_Clear"),
            CloseButtonText = Loc.Get("Code_Common_Cancel"),
            XamlRoot = this.XamlRoot
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await _library.ClearLibraryAsync();
        }
    }
}
