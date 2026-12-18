using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using HydrogenPlayer.Helpers;

namespace HydrogenPlayer.Models;

public sealed class Track : INotifyPropertyChanged
{
    private bool _isFavorite;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string FilePath { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Artist { get; set; } = Loc.Get("Code_Common_UnknownArtist");
    public string Album { get; set; } = Loc.Get("Code_Common_UnknownAlbum");
    public string Genre { get; set; } = string.Empty;
    public TimeSpan Duration { get; set; }
    public long FileSize { get; set; }
    public DateTimeOffset DateAdded { get; set; } = DateTimeOffset.Now;
    public string? AlbumArtPath { get; set; }
    public bool RestoreAlbumArt { get; set; }
    public string? LyricsPath { get; set; }

    public bool IsFavorite
    {
        get => _isFavorite;
        set
        {
            if (_isFavorite == value)
            {
                return;
            }

            _isFavorite = value;
            if (!value)
            {
                DateFavorited = null;
            }
            else if (DateFavorited is null)
            {
                DateFavorited = DateTimeOffset.Now;
            }

            OnPropertyChanged();
        }
    }

    public DateTimeOffset? DateFavorited { get; set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    [JsonIgnore]
    public string DurationText => Duration <= TimeSpan.Zero
        ? "--:--"
        : Duration.TotalHours >= 1
            ? Duration.ToString(@"h\:mm\:ss")
            : Duration.ToString(@"m\:ss");

    [JsonIgnore]
    public string ArtistAlbumText => $"{Artist} · {Album}";

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    internal Track Clone()
    {
        var clone = new Track
        {
            Id = Id,
            FilePath = FilePath,
            Title = Title,
            Artist = Artist,
            Album = Album,
            Genre = Genre,
            Duration = Duration,
            FileSize = FileSize,
            DateAdded = DateAdded,
            AlbumArtPath = AlbumArtPath,
            RestoreAlbumArt = RestoreAlbumArt,
            LyricsPath = LyricsPath,
            DateFavorited = DateFavorited
        };
        clone._isFavorite = _isFavorite;
        return clone;
    }
}

public sealed class Playlist
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public DateTimeOffset DateCreated { get; set; } = DateTimeOffset.Now;
    public string? CoverPath { get; set; }
    public ObservableCollection<Track> Tracks { get; set; } = new();

    [JsonIgnore]
    public string TrackCountText => Loc.Format("Code_Common_TrackCount", Tracks.Count);

    [JsonIgnore]
    public string? DisplayCoverPath => CoverPath ??
        Tracks.FirstOrDefault(track => !string.IsNullOrWhiteSpace(track.AlbumArtPath))?.AlbumArtPath;

    internal Playlist Clone()
    {
        return new Playlist
        {
            Id = Id,
            Name = Name,
            DateCreated = DateCreated,
            CoverPath = CoverPath,
            Tracks = new ObservableCollection<Track>(Tracks.Select(track => track.Clone()))
        };
    }
}

public sealed record AlbumReference(string Name, string Artist);

public enum RepeatMode
{
    Off,
    All,
    One
}

public enum AppThemeMode
{
    System,
    Light,
    Dark
}

public enum WindowStateMode
{
    Normal,
    Maximized
}

public enum WindowBackdropMode
{
    None,
    Acrylic,
    Blur,
    Mica
}

public enum LyricAlignment
{
    Left,
    Center,
    Right
}

public enum LyricTransition
{
    Fade,
    Slide,
    Scale,
    None
}

public enum LyricBackground
{
    Cover,
    Gradient,
    Solid,
    Animated
}

public sealed class PlayerSettings
{
    public double Volume { get; set; } = 0.7;
    public bool Shuffle { get; set; }
    public RepeatMode RepeatMode { get; set; }
    public bool FadeInOut { get; set; } = true;
    public Dictionary<string, string> Shortcuts { get; set; } = new();
    public bool ShowTrayIcon { get; set; } = true;
    public double[] SynthBandGains { get; set; } = { 0, 0, 0, 0, 0 };
    public AppThemeMode Theme { get; set; } = AppThemeMode.System;
    public string Language { get; set; } = string.Empty;
    public string AccentColor { get; set; } = string.Empty;
    public List<string> RecentAccentColors { get; set; } = new();
    public WindowBackdropMode Backdrop { get; set; } = WindowBackdropMode.None;
    public double LyricsFontSize { get; set; } = 24;
    public double LyricsLineSpacing { get; set; } = 20;
    public bool LyricsKaraoke { get; set; } = true;
    public bool LyricsCurrentLineScale { get; set; } = true;
    public bool LyricsDimSurrounding { get; set; } = true;
    public bool LyricsShowTranslation { get; set; } = true;
    public bool LyricsShowTranslationLabel { get; set; }
    public int LyricsFontWeight { get; set; } = 600;
    public double LyricsHorizontalOffset { get; set; }
    public double LyricsActiveLinePosition { get; set; } = 0.25;
    public int LyricsOffsetMs { get; set; }
    public string LyricsFontColor { get; set; } = "#FFFFFF";
    public List<string> RecentLyricsColors { get; set; } = new();
    public string LyricsFontFamily { get; set; } = "Microsoft YaHei UI";
    public LyricAlignment LyricsAlignment { get; set; } = LyricAlignment.Left;
    public LyricTransition LyricsTransition { get; set; } = LyricTransition.Fade;
    public LyricBackground LyricsBackground { get; set; } = LyricBackground.Cover;
    public bool HasLaunchedBefore { get; set; }
    public WindowStateMode WindowState { get; set; } = WindowStateMode.Normal;
    public double WindowLeft { get; set; }
    public double WindowTop { get; set; }
    public double WindowWidth { get; set; } = 1280;
    public double WindowHeight { get; set; } = 800;
    public int? WindowLeftPx { get; set; }
    public int? WindowTopPx { get; set; }
    public int? WindowWidthPx { get; set; }
    public int? WindowHeightPx { get; set; }

    internal PlayerSettings Clone()
    {
        var clone = (PlayerSettings)MemberwiseClone();
        clone.Shortcuts = new Dictionary<string, string>(Shortcuts, Shortcuts.Comparer);
        clone.SynthBandGains = (double[])SynthBandGains.Clone();
        clone.RecentAccentColors = new List<string>(RecentAccentColors);
        clone.RecentLyricsColors = new List<string>(RecentLyricsColors);
        return clone;
    }
}

public sealed class LibraryState
{
    public ObservableCollection<Track> Tracks { get; set; } = new();
    public ObservableCollection<Playlist> Playlists { get; set; } = new();
    public string? PortableRoot { get; set; }
    public ObservableCollection<string> Folders { get; set; } = new();
    public ObservableCollection<string> RecentTrackIds { get; set; } = new();
    public Dictionary<string, string> ArtistImages { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public PlayerSettings Settings { get; set; } = new();

    internal LibraryState Clone()
    {
        return new LibraryState
        {
            PortableRoot = PortableRoot,
            Tracks = new ObservableCollection<Track>(Tracks.Select(track => track.Clone())),
            Playlists = new ObservableCollection<Playlist>(Playlists.Select(playlist => playlist.Clone())),
            Folders = new ObservableCollection<string>(Folders),
            RecentTrackIds = new ObservableCollection<string>(RecentTrackIds),
            ArtistImages = new Dictionary<string, string>(ArtistImages, ArtistImages.Comparer),
            Settings = Settings.Clone()
        };
    }

    internal void Normalize()
    {
        Tracks ??= new();
        Playlists ??= new();
        Folders ??= new();
        RecentTrackIds ??= new();
        ArtistImages ??= new(StringComparer.OrdinalIgnoreCase);
        Settings ??= new();
        Settings.Shortcuts ??= new();

        Settings.SynthBandGains ??= new[] { 0d, 0d, 0d, 0d, 0d };
        Settings.RecentAccentColors ??= new();
        Settings.RecentLyricsColors ??= new();
        Settings.AccentColor ??= string.Empty;
        Settings.Language ??= string.Empty;
        Settings.LyricsFontColor ??= "#FFFFFF";
        Settings.LyricsFontFamily ??= "Microsoft YaHei UI";

        foreach (var track in Tracks.Where(track => track is null).ToList())
        {
            Tracks.Remove(track);
        }

        foreach (var playlist in Playlists.Where(playlist => playlist is null).ToList())
        {
            Playlists.Remove(playlist);
        }

        foreach (var playlist in Playlists)
        {
            playlist.Name ??= string.Empty;
            playlist.Tracks ??= new();
            foreach (var track in playlist.Tracks.Where(track => track is null).ToList())
            {
                playlist.Tracks.Remove(track);
            }

            foreach (var track in playlist.Tracks)
            {
                NormalizeTrack(track);
            }
        }

        foreach (var track in Tracks)
        {
            NormalizeTrack(track);
        }

        foreach (var folder in Folders.Where(folder => string.IsNullOrWhiteSpace(folder)).ToList())
        {
            Folders.Remove(folder);
        }

        foreach (var id in RecentTrackIds.Where(id => string.IsNullOrWhiteSpace(id)).ToList())
        {
            RecentTrackIds.Remove(id);
        }

        foreach (var key in ArtistImages.Where(pair => string.IsNullOrWhiteSpace(pair.Key) || pair.Value is null)
                     .Select(pair => pair.Key)
                     .ToList())
        {
            ArtistImages.Remove(key);
        }
    }

    private static void NormalizeTrack(Track track)
    {
        track.Id = string.IsNullOrWhiteSpace(track.Id) ? Guid.NewGuid().ToString("N") : track.Id;
        track.FilePath ??= string.Empty;
        track.Title ??= string.Empty;
        track.Artist ??= Loc.Get("Code_Common_UnknownArtist");
        track.Album ??= Loc.Get("Code_Common_UnknownAlbum");
        track.Genre ??= string.Empty;
    }
}
