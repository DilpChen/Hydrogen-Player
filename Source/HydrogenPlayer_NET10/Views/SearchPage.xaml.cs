using HydrogenPlayer.Helpers;
using HydrogenPlayer.Controls;
using HydrogenPlayer.Models;
using HydrogenPlayer.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HydrogenPlayer.Views;

public sealed partial class SearchPage : Page
{
    private readonly MusicLibraryService _library = App.Library;
    private readonly PlaybackService _player = App.Player;
    private IReadOnlyList<Track> _results = Array.Empty<Track>();
    private bool _isLoaded;

    public SearchPage()
    {
        InitializeComponent();
        Unloaded += SearchPage_Unloaded;
        SearchBoxControl.QuerySubmitted += (_, _) => UpdateResults(SearchBoxControl.Text);
        SearchBoxControl.TextChanged += (_, _) => UpdateResults(SearchBoxControl.Text);
        SearchResults.Visibility = Visibility.Collapsed;
    }

    internal void FocusSearch() => SearchBoxControl.Focus(FocusState.Programmatic);

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        _isLoaded = true;
        _library.LibraryChanged -= Library_LibraryChanged;
        _library.LibraryChanged += Library_LibraryChanged;
        DispatcherQueue.TryEnqueue(() => SearchBoxControl.Focus(FocusState.Programmatic));

        try
        {
            await _library.InitializeAsync();
            if (_isLoaded)
            {
                UpdateResults(SearchBoxControl.Text);
            }
        }
        catch (CorruptLibraryException)
        {
            // MainWindow owns the backup/recovery dialog.
        }
    }

    private void SearchPage_Unloaded(object sender, RoutedEventArgs e)
    {
        _isLoaded = false;
        _library.LibraryChanged -= Library_LibraryChanged;
    }

    private void Library_LibraryChanged(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_isLoaded)
            {
                UpdateResults(SearchBoxControl.Text);
            }
        });
    }

    private void UpdateResults(string query)
    {
        _results = _library.Search(query).OrderBy(track => track.Title).ToList();
        SearchResults.Tracks = _results;
        ResultSummary.Text = _results.Count == 0 ? string.Empty : Loc.Format("Code_SearchPage_ResultSummary", _results.Count);
        SearchEmptyState.Visibility = _results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SearchResults.Visibility = _results.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SearchResults_TrackActivated(object? sender, Track track) => _player.PlayTracks(_results, track);
}
