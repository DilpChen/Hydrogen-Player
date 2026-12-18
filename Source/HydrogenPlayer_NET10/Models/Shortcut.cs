using HydrogenPlayer.Helpers;
using Windows.System;

namespace HydrogenPlayer.Models;

internal sealed record Shortcut(string Id, string Label, VirtualKey Key, bool Shift = false)
{
    internal static readonly Shortcut[] All =
    [
        new("Search", Loc.Get("Code_Shortcut_Search"), VirtualKey.K),
        new("Play", Loc.Get("Code_Shortcut_PlayPause"), VirtualKey.P),
        new("Previous", Loc.Get("Code_Common_PreviousTrack"), VirtualKey.Left, true),
        new("Next", Loc.Get("Code_Common_NextTrack"), VirtualKey.Right, true),
        new("Louder", Loc.Get("Code_Shortcut_VolumeUp"), VirtualKey.Up, true),
        new("Quieter", Loc.Get("Code_Shortcut_VolumeDown"), VirtualKey.Down, true),
        new("Timer", Loc.Get("Code_Shortcut_SleepTimer"), VirtualKey.T)
    ];

    public Chord Current
    {
        get
        {
            var map = App.Library.State.Settings.Shortcuts;
            if (map.TryGetValue(Id, out var raw))
            {
                if (raw == "") return default;
                if (raw?.Split(':') is [var mods, var key] && int.TryParse(mods, out var m) && int.TryParse(key, out var k))
                {
                    var chord = new Chord((VirtualKeyModifiers)m, (VirtualKey)k);
                    if (chord.Valid) return chord;
                }
            }
            return new(VirtualKeyModifiers.Control | (Shift ? VirtualKeyModifiers.Shift : 0), Key);
        }
    }
}

internal readonly record struct Chord(VirtualKeyModifiers Mods, VirtualKey Key)
{
    public bool Valid => (Mods & ~(VirtualKeyModifiers.Control | VirtualKeyModifiers.Menu | VirtualKeyModifiers.Shift)) == 0 &&
        (Key is >= VirtualKey.F1 and <= VirtualKey.F12 ||
         ((Mods & (VirtualKeyModifiers.Control | VirtualKeyModifiers.Menu)) != 0 &&
           Key is >= VirtualKey.A and <= VirtualKey.Z or >= VirtualKey.Number0 and <= VirtualKey.Number9
           or >= VirtualKey.Left and <= VirtualKey.Down or VirtualKey.Space)) &&
        !(Key == VirtualKey.F4 && Mods.HasFlag(VirtualKeyModifiers.Menu)) &&
        !(Key == VirtualKey.Space && Mods.HasFlag(VirtualKeyModifiers.Menu));

    public string Code => Key == VirtualKey.None ? "" : $"{(int)Mods}:{(int)Key}";
    public override string ToString()
    {
        if (Key == VirtualKey.None) return Loc.Get("Code_Shortcut_NotSet");
        var name = Key switch
        {
            VirtualKey.Left => "←", VirtualKey.Right => "→", VirtualKey.Up => "↑", VirtualKey.Down => "↓",
            VirtualKey.Space => Loc.Get("Code_Shortcut_Space"),
            >= VirtualKey.Number0 and <= VirtualKey.Number9 => ((char)Key).ToString(),
            _ => Key.ToString()
        };
        return (Mods.HasFlag(VirtualKeyModifiers.Control) ? "Ctrl + " : "") +
               (Mods.HasFlag(VirtualKeyModifiers.Menu) ? "Alt + " : "") +
               (Mods.HasFlag(VirtualKeyModifiers.Shift) ? "Shift + " : "") + name;
    }
}
