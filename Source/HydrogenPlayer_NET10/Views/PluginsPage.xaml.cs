using System.Diagnostics;
using System.IO.Compression;
using HydrogenPlayer.Helpers;
using HydrogenPlayer.Plugins;
using HydrogenPlayer.Plugins.Abstractions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using WinRT.Interop;

namespace HydrogenPlayer.Views;

public sealed partial class PluginsPage : Page
{
    private static PluginManager Host => App.Plugins;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly List<PluginViewItem> _items = [];
    private int _previewRequest;
    private bool _updating;
    private bool _busy;
    private bool Chinese => Loc.Get("Ext_Locale") == "zh";
    private PluginViewItem? Selected => Results.SelectedItem as PluginViewItem;

    public PluginsPage()
    {
        InitializeComponent();
        _delay.Tick += (_, _) => SaveRange();
        _clock.Tick += (_, _) => RefreshSummary();
        Label(FolderButton, Loc.Get("Xaml_SettingsPage_PluginsOpenFolderButton_Content"));
        Label(RefreshButton, Loc.Get("Xaml_SettingsPage_PluginsRefreshButton_Content"));
    }

    private static void Label(FrameworkElement target, string label)
    {
        ToolTipService.SetToolTip(target, label);
        AutomationProperties.SetName(target, label);
    }

    private void Page_Loaded(object sender, RoutedEventArgs args)
    {
        Host.PluginsChanged += OnPluginsChanged;
        RefreshList();
    }

    private void Page_Unloaded(object sender, RoutedEventArgs args)
    {
        Host.PluginsChanged -= OnPluginsChanged;
        SaveRange();
        _previewRequest++;
        _clock.Stop();
        _summary = null;
        Options.Children.Clear();
    }

    private void OnPluginsChanged(object? sender, EventArgs args)
    {
        if (!_busy && IsLoaded) RefreshList();
    }

    private void RefreshList(string? focus = null)
    {
        try
        {
            var installed = Host.Plugins.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);
            UpdateLab(installed.Values.Count(p => p.IsLoaded));
            var catalog = Host.Catalog().ToList();
            _items.Clear();
            foreach (var manifest in Host.Installed)
                _items.Add(new(manifest, null, installed[manifest.Id], Chinese));
            foreach (var package in catalog.Where(c => !installed.ContainsKey(c.Manifest.Id)))
                _items.Add(new(package.Manifest, package, null, Chinese));
            ApplyFilter(focus);
        }
        catch (Exception e) { Report(e); }
    }

    private void Search_Changed(object sender, TextChangedEventArgs args) { if (IsLoaded) ApplyFilter(); }
    private void Filter_Changed(object sender, SelectionChangedEventArgs args) { if (IsLoaded) ApplyFilter(); }
    private void Results_Changed(object sender, SelectionChangedEventArgs args)
    {
        if (!_updating && IsLoaded) ShowDetails();
    }

    private void ApplyFilter(string? focus = null)
    {
        if (_updating) return;
        var query = SearchBox.Text.Trim();
        var previous = focus ?? Selected?.Manifest.Id;
        var matching = _items
            .Where(item => Filter.SelectedIndex switch { 1 => item.IsEnabled, 2 => !item.IsEnabled, _ => true })
            .Where(item => string.Join(" ", item.Name, item.Manifest.Name, item.Manifest.Id, item.Manifest.Author,
                item.Category, item.Description).Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderBy(item => item.Manifest.Category).ThenBy(item => item.Name).ToList();
        _updating = true;
        try
        {
            Results.ItemsSource = matching;
            Results.SelectedItem = matching.Find(item => item.Manifest.Id == previous) ?? matching.FirstOrDefault();
            Empty.Visibility = matching.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally { _updating = false; }
        ShowDetails();
    }

    private void ShowDetails()
    {
        SaveRange();
        _previewRequest++;
        _clock.Stop();
        _summary = null;
        Options.Children.Clear();
        Preview.ImageSource = null;
        Details.Visibility = Selected == null ? Visibility.Collapsed : Visibility.Visible;
        if (Selected is not { } item) return;
        Details.ChangeView(null, 0, null, true);
        var m = item.Manifest;
        var state = item.Installed;
        Hero.Background = item.Tile;
        HeroIcon.Glyph = item.Glyph;
        Category.Text = item.Subtitle;
        UpdatePrediction(item);
        Heading.Text = item.Name;
        Credit.Text = $"{m.Author}  ·  v{m.Version}";
        Description.Text = item.Description;
        Identifier.Text = $"{m.Id}   ·   API {m.ApiVersion}";
        ActionButton.Content = Loc.Get(item.IsEnabled ? "Ext_Disable" : "Ext_Enable");
        Uninstall.Visibility = Files.Visibility = state == null ? Visibility.Collapsed : Visibility.Visible;
        Status.Text = state?.Error != null ? Loc.Format("Code_SettingsPage_PluginsFailed", state.Error)
            : state?.IsLoaded == true ? "" : Loc.Get(state == null ? "Ext_BundledHint" : "Ext_Trust");
        Status.Visibility = Status.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        try
        {
            if (Host.Active(m.Id) is { } active) BuildOptions(active);
            LoadPreview(item);
        }
        catch (Exception ex) { Report(ex); }
    }

    private async void LoadPreview(PluginViewItem item)
    {
        var request = ++_previewRequest;
        try
        {
            Microsoft.UI.Xaml.Media.ImageSource? image = null;
            if (Host.Active(item.Manifest.Id)?.Instance is IBackdropProvider provider &&
                provider.GetBackdrop(null) is { } layer)
            {
                image = await MainWindow.ReadBackdropAsync(layer.Path, layer.Blur);
            }
            else if (item.Manifest.Preview is { } file && Path.GetFileName(file) == file &&
                     file.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            {
                if (item.Package != null)
                {
                    using var zip = ZipFile.OpenRead(item.Package.FilePath);
                    if (zip.GetEntry(file) is not { Length: <= 524288 } asset) return;
                    using var data = new MemoryStream();
                    using (var stream = asset.Open()) stream.CopyTo(data);
                    data.Position = 0;
                    using var input = data.AsRandomAccessStream();
                    var svg = new SvgImageSource { RasterizePixelWidth = 1200 };
                    if (await svg.SetSourceAsync(input) == SvgImageSourceLoadStatus.Success) image = svg;
                }
                else image = await MainWindow.ReadBackdropAsync(Path.Combine(Host.DirectoryFor(item.Manifest.Id), file));
            }
            if (request == _previewRequest && ReferenceEquals(item, Selected)) Preview.ImageSource = image;
        }
        catch (Exception ex) { if (request == _previewRequest && ReferenceEquals(item, Selected)) Report(ex); }
    }

    private void Report(Exception error)
    {
        Notice.Message = error.Message;
        Notice.Severity = InfoBarSeverity.Error;
        Notice.IsOpen = true;
    }

    private async Task RunAsync(Func<Task<string?>> action)
    {
        if (_busy) return;
        SaveRange();
        Notice.IsOpen = false;
        _busy = true;
        Import.IsEnabled = ActionButton.IsEnabled = Uninstall.IsEnabled = RefreshButton.IsEnabled = false;
        try
        {
            var focus = await action();
            if (focus != null && IsLoaded)
            {
                _updating = true;
                Filter.SelectedIndex = 0;
                SearchBox.Text = "";
                _updating = false;
                RefreshList(focus);
            }
        }
        catch (Exception ex) { Report(ex); if (IsLoaded) RefreshList(); }
        finally
        {
            _busy = false;
            Import.IsEnabled = ActionButton.IsEnabled = Uninstall.IsEnabled = RefreshButton.IsEnabled = true;
        }
    }

    private async Task<bool> Confirm(string title, string body, string button)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, RequestedTheme = ActualTheme, Title = title, Content = body,
            PrimaryButtonText = button, CloseButtonText = Loc.Get("Code_Common_Cancel"),
            DefaultButton = ContentDialogButton.Close
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private async void Action_Click(object sender, RoutedEventArgs args)
    {
        if (Selected is not { } item) return;
        await RunAsync(async () =>
        {
            if (item.Package != null)
            {
                await Host.InstallAsync(item.Package);
                Host.SetEnabled(item.Manifest.Id, true);
                return item.Manifest.Id;
            }
            Host.SetEnabled(item.Manifest.Id, !item.Installed!.IsEnabled);
            RefreshList(item.Manifest.Id);
            return null;
        });
    }

    private async void Import_Click(object sender, RoutedEventArgs args)
    {
        await RunAsync(async () =>
        {
            var path = FileDialogService.PickFile(WindowNative.GetWindowHandle(App.MainWindow), Loc.Get("ExtensionsImport.Text"),
                "Hydrogen Player (*.hpplugin, *.zip)", "*.hpplugin;*.zip");
            if (path == null) return null;
            var package = ExtensionPackage.Inspect(path);
            var m = package.Manifest;
            if (!await Confirm(Loc.Get("Ext_Install"), $"{m.Name}  ·  {m.Version}\n{m.Author}\n{m.Id}\n\n" + Loc.Get("Ext_Trust"),
                Loc.Get("Ext_Install"))) return null;
            await Host.InstallAsync(package);
            return m.Id;
        });
    }

    private async void Uninstall_Click(object sender, RoutedEventArgs args)
    {
        if (Selected is not { } item) return;
        await RunAsync(async () =>
        {
            if (!await Confirm(item.Name, Loc.Get("Ext_RemoveHint"), Loc.Get("ExtUninstall.Content"))) return null;
            Host.Uninstall(item.Manifest.Id);
            return item.Manifest.Id;
        });
    }

    private void Refresh_Click(object sender, RoutedEventArgs args)
    {
        try { SaveRange(); Notice.IsOpen = false; Host.Reload(); }
        catch (Exception ex) { Report(ex); }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs args) => OpenFolder(Host.PluginsDirectory);
    private void Files_Click(object sender, RoutedEventArgs args)
    {
        if (Selected?.Installed is { } plugin) OpenFolder(Host.DirectoryFor(plugin.Id));
    }
    private void OpenFolder(string directory)
    {
        try { Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true }); }
        catch (Exception ex) { Report(ex); }
    }
}
