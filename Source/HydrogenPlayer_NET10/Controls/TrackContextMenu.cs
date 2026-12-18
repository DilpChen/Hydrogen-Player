using HydrogenPlayer.Helpers;
using HydrogenPlayer.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace HydrogenPlayer.Controls;

internal static class TrackContextMenu
{
    public static MenuFlyout Create(FrameworkElement owner, IReadOnlyList<Track> selectedTracks, Action clear, string? playlistId, Action? select = null)
    {
        var flyout = new MenuFlyout();
        void Add(string key, Action action)
        {
            var item = new MenuFlyoutItem { Text = Loc.Get(key) };
            item.Click += (_, _) => { clear(); action(); };
            flyout.Items.Add(item);
        }

        if (selectedTracks.Count == 0) return flyout;
        if (select != null) Add("Code_SelectTrack", select);
        Add("Code_Common_Play", () => App.Player.PlayTracks(selectedTracks, selectedTracks[0]));
        var favorite = selectedTracks.Any(track => !track.IsFavorite);
        Add(favorite ? "Code_TrackContextMenu_AddToFavorites" : "Code_UnfavoriteTracks",
            () => App.Library.SetFavorites(selectedTracks, favorite));

        var addToPlaylistItem = new MenuFlyoutSubItem { Text = Loc.Get("Code_TrackContextMenu_AddToPlaylist") };
        var playlists = App.Library.State.Playlists
            .OrderBy(playlist => playlist.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (playlists.Count == 0)
        {
            addToPlaylistItem.Items.Add(new MenuFlyoutItem
            {
                Text = Loc.Get("Code_Common_None"),
                IsEnabled = false
            });
        }
        else
        {
            foreach (var playlist in playlists)
            {
                var playlistItem = new MenuFlyoutItem { Text = playlist.Name };
                playlistItem.Click += (_, _) => { clear(); App.Library.AddToPlaylist(playlist.Id, selectedTracks); };
                addToPlaylistItem.Items.Add(playlistItem);
            }
        }

        flyout.Items.Add(addToPlaylistItem);
        if (playlistId != null)
        {
            flyout.Items.Add(new MenuFlyoutSeparator());
            Add("Code_PlaylistPage_RemoveFromPlaylist", () => App.Library.RemoveFromPlaylist(playlistId, selectedTracks));
        }
        flyout.Items.Add(new MenuFlyoutSeparator());
        var delete = new MenuFlyoutItem { Text = Loc.Get("Code_Common_Delete"), Icon = new SymbolIcon(Symbol.Delete) };
        delete.Click += async (_, _) => await ConfirmDeletionAsync(owner, selectedTracks, clear);
        flyout.Items.Add(delete);
        return flyout;
    }

    private static async Task ConfirmDeletionAsync(FrameworkElement owner, IReadOnlyList<Track> tracks, Action clear)
    {
        if (owner.XamlRoot is null) return;
        var files = new CheckBox { Content = Loc.Get("Code_DeleteFilesOption"), IsChecked = false };
        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(new TextBlock { Text = Loc.Get("Code_DeleteScope"), TextWrapping = TextWrapping.Wrap });
        body.Children.Add(new ScrollViewer
        {
            MaxHeight = 132,
            Content = new TextBlock { Text = string.Join(Environment.NewLine, tracks.Select(t => t.FilePath)),
                FontSize = 12, TextWrapping = TextWrapping.Wrap }
        });
        body.Children.Add(files);
        var dialog = new ContentDialog
        {
            XamlRoot = owner.XamlRoot, RequestedTheme = owner.ActualTheme,
            Title = Loc.Format("Code_DeleteSelection", tracks.Count),
            Content = body, PrimaryButtonText = Loc.Get("Code_RemoveLibrary"),
            CloseButtonText = Loc.Get("Code_Common_Cancel"), DefaultButton = ContentDialogButton.Close
        };
        files.Checked += (_, _) => dialog.PrimaryButtonText = Loc.Get("Code_TrackContextMenu_DeleteMusicFile");
        files.Unchecked += (_, _) => dialog.PrimaryButtonText = Loc.Get("Code_RemoveLibrary");
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        string message;
        try
        {
            var failures = await App.Library.RemoveTracksAsync(tracks, files.IsChecked == true);
            clear();
            if (failures.Count == 0) return;
            message = Loc.Format("Code_RecycleFailed", failures.Count) + Environment.NewLine +
                string.Join(Environment.NewLine, failures.Take(5));
        }
        catch (Exception ex) { message = ex.Message; }
        await new ContentDialog
        {
            XamlRoot = dialog.XamlRoot, RequestedTheme = dialog.RequestedTheme,
            Title = Loc.Get("Code_TrackContextMenu_DeleteFailedTitle"), Content = message,
            CloseButtonText = Loc.Get("Code_Common_OK")
        }.ShowAsync();
    }

    internal static Track? FindTrack(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is FrameworkElement { DataContext: Track track })
            {
                return track;
            }

            source = VisualTreeHelper.GetParent(source);
        }

        return null;
    }

    private static async Task ShowPropertiesAsync(FrameworkElement target, Track track)
    {
        var fileSize = track.FileSize / 1024.0 / 1024.0;
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(new TextBlock { Text = Loc.Format("Code_TrackContextMenu_PropertyTitle", track.Title), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        panel.Children.Add(new TextBlock { Text = Loc.Format("Code_TrackContextMenu_PropertyArtist", track.Artist) });
        panel.Children.Add(new TextBlock { Text = Loc.Format("Code_TrackContextMenu_PropertyAlbum", track.Album) });
        panel.Children.Add(new TextBlock { Text = Loc.Format("Code_TrackContextMenu_PropertyDuration", track.DurationText) });
        panel.Children.Add(new TextBlock { Text = Loc.Format("Code_TrackContextMenu_PropertyFormat", Path.GetExtension(track.FilePath).TrimStart('.').ToUpperInvariant()) });
        panel.Children.Add(new TextBlock { Text = Loc.Format("Code_TrackContextMenu_PropertyFileSize", fileSize) });
        panel.Children.Add(new TextBlock
        {
            Text = Loc.Format("Code_TrackContextMenu_PropertyFilePath", track.FilePath),
            TextWrapping = TextWrapping.Wrap
        });

        var dialog = new ContentDialog
        {
            XamlRoot = target.XamlRoot,
            RequestedTheme = target.ActualTheme,
            Title = Loc.Get("Code_TrackContextMenu_SongPropertiesTitle"),
            Content = panel,
            CloseButtonText = Loc.Get("Code_Common_OK")
        };
        await dialog.ShowAsync();
    }
}
