using HydrogenPlayer.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace HydrogenPlayer.Controls;

public sealed partial class TrackGalleryControl : UserControl
{
    private readonly TrackSelectionHelper _selection;

    public static readonly DependencyProperty TracksProperty = DependencyProperty.Register(
        nameof(Tracks),
        typeof(IEnumerable<Track>),
        typeof(TrackGalleryControl),
        new PropertyMetadata(null));

    public TrackGalleryControl()
    {
        InitializeComponent();
        _selection = new TrackSelectionHelper(this, TrackGridView, SelectionBar);
    }

    public IEnumerable<Track>? Tracks
    {
        get => (IEnumerable<Track>?)GetValue(TracksProperty);
        set => SetValue(TracksProperty, value);
    }

    public event EventHandler<Track>? TrackActivated;

    private void TrackGridView_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is Track track && !_selection.HandleClick(track))
            TrackActivated?.Invoke(this, track);
    }

    private void SelectionCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: Track track })
            _selection.HandleClick(track, checkbox: true);
    }

    private void FavoriteButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Track track })
        {
            App.Library.ToggleFavorite(track);
        }
    }
}
