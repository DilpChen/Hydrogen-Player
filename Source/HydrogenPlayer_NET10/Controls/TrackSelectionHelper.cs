using HydrogenPlayer.Helpers;
using HydrogenPlayer.Models;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI.Core;

namespace HydrogenPlayer.Controls;

// Selection belongs to the current view, never to the shared Track model.
internal sealed class TrackSelectionHelper
{
    private readonly ListViewBase _view;
    private readonly CommandBar _bar;
    private readonly TextBlock _count = new()
    {
        Margin = new Thickness(12, 0, 8, 0),
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Left,
        TextWrapping = TextWrapping.NoWrap
    };
    private readonly HashSet<Track> _selected = new();
    private Track? _anchor;
    private ContentControl? _hover;
    public string? PlaylistId { get; set; }

    public TrackSelectionHelper(UserControl owner, ListViewBase view, CommandBar bar)
    {
        _view = view;
        _bar = bar;
        _bar.VerticalContentAlignment = VerticalAlignment.Center;
        bar.Content = _count;
        Add(Symbol.SelectAll, "Code_SelectAllTracks", SelectAll);
        Add(Symbol.Play, "Code_Common_Play", () => Play(Ordered()));
        var more = new AppBarButton { Icon = new SymbolIcon(Symbol.More), Label = Loc.Get("Code_TrackActions") };
        more.Click += (_, _) => TrackContextMenu.Create(view, Ordered(), Clear, PlaylistId).ShowAt(more);
        bar.PrimaryCommands.Add(more);
        Add(Symbol.Cancel, "Code_Common_Cancel", Clear);

        view.ContainerContentChanging += (_, args) =>
        {
            if (args.ItemContainer is not ContentControl item) return;
            if (args.InRecycleQueue && item == _hover) _hover = null;
            item.Loaded -= Loaded;
            item.PointerEntered -= Enter;
            item.PointerExited -= Exit;
            if (args.InRecycleQueue) return;
            item.Loaded += Loaded;
            item.PointerEntered += Enter;
            item.PointerExited += Exit;
            Update(item);
        };
        view.RegisterPropertyChangedCallback(ItemsControl.ItemsSourceProperty, (_, _) => Clear());
        owner.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => Clear());
        owner.Unloaded += (_, _) => Clear();
        owner.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.A && Down(VirtualKey.Control)) SelectAll();
            else if (e.Key == VirtualKey.Escape && _selected.Count > 0) Clear();
            else return;
            e.Handled = true;
        };
        view.RightTapped += (_, e) =>
        {
            if (TrackContextMenu.FindTrack(e.OriginalSource as DependencyObject) is not Track track) return;
            var group = _selected.Contains(track);
            if (!group) Clear();
            TrackContextMenu.Create(view, group ? Ordered() : new[] { track }, Clear, PlaylistId, group ? null : () => HandleClick(track, true))
                .ShowAt(view, e.GetPosition(view));
            e.Handled = true;
        };
    }

    private void Add(Symbol icon, string label, Action action)
    {
        var button = new AppBarButton { Icon = new SymbolIcon(icon), Label = Loc.Get(label) };
        button.Click += (_, _) => action();
        _bar.PrimaryCommands.Add(button);
    }

    private static bool Down(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    private List<Track> Ordered() => _view.Items.OfType<Track>().Where(_selected.Contains).ToList();

    private void Play(List<Track> tracks)
    {
        Clear();
        if (tracks.Count > 0) App.Player.PlayTracks(tracks, tracks[0]);
    }

    public bool HandleClick(Track track, bool checkbox = false)
    {
        var shift = Down(VirtualKey.Shift);
        var ctrl = Down(VirtualKey.Control);
        if (!checkbox && !ctrl && !shift && _selected.Count == 0)
        {
            _anchor = track;
            return false;
        }

        var start = shift && _anchor != null ? _view.Items.IndexOf(_anchor) : -1;
        if (start >= 0)
        {
            var end = _view.Items.IndexOf(track);
            if (end < 0) return true;
            if (!ctrl) _selected.Clear();
            for (var i = Math.Min(start, end); i <= Math.Max(start, end); i++)
                _selected.Add((Track)_view.Items[i]);
        }
        else
        {
            if (!_selected.Add(track)) _selected.Remove(track);
            _anchor = track;
        }
        Refresh();
        return true;
    }

    private void SelectAll()
    {
        _selected.UnionWith(_view.Items.OfType<Track>());
        Refresh();
    }

    private void Clear()
    {
        _anchor = null;
        if (_selected.Count == 0) return;
        _selected.Clear();
        Refresh();
    }

    private void Refresh()
    {
        _bar.Visibility = _selected.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        _count.Text = Loc.Format("Code_SelectedTracks", _selected.Count);
        if (_view.ItemsPanelRoot is Panel panel)
            foreach (var item in panel.Children.OfType<ContentControl>()) Update(item);
    }

    private void Loaded(object sender, RoutedEventArgs e) => Update((ContentControl)sender);
    private void Enter(object sender, PointerRoutedEventArgs e)
    {
        var old = _hover;
        _hover = (ContentControl)sender;
        if (old != null) Update(old);
        Update(_hover);
    }

    private void Exit(object sender, PointerRoutedEventArgs e)
    {
        if (!ReferenceEquals(sender, _hover)) return;
        _hover = null;
        Update((ContentControl)sender);
    }

    private void Update(ContentControl item)
    {
        if (item.ContentTemplateRoot is not FrameworkElement root ||
            root.FindName("HoverSelectionCheckBox") is not CheckBox box) return;
        var selected = item.Content is Track track && _selected.Contains(track);
        box.IsChecked = selected;
        box.Visibility = selected || item == _hover || _selected.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
