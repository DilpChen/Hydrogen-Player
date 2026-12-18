using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HydrogenPlayer.Controls;

public sealed partial class ViewModeSelector : UserControl
{
    private bool _updatingSelection;

    public static readonly DependencyProperty SelectedIndexProperty = DependencyProperty.Register(
        nameof(SelectedIndex),
        typeof(int),
        typeof(ViewModeSelector),
        new PropertyMetadata(0, OnSelectedIndexChanged));

    public ViewModeSelector()
    {
        InitializeComponent();
    }

    public int SelectedIndex
    {
        get => (int)GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    public event EventHandler? SelectionChanged;

    private static void OnSelectedIndexChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is not ViewModeSelector selector || selector.ViewSegmented is null)
        {
            return;
        }

        selector._updatingSelection = true;
        selector.ViewSegmented.SelectedIndex = Math.Clamp((int)args.NewValue, 0, 1);
        selector._updatingSelection = false;
    }

    private void ViewSegmented_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingSelection || sender is not Segmented segmented || segmented.SelectedIndex < 0)
        {
            return;
        }

        if (SelectedIndex == segmented.SelectedIndex)
        {
            return;
        }

        SelectedIndex = segmented.SelectedIndex;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }
}
