using System.Runtime.InteropServices;

namespace HydrogenPlayer.Helpers;

internal sealed record ShellAudioMetadata(
    string Title,
    string Artist,
    string Album,
    string Genre,
    TimeSpan Duration);

internal static class ShellAudioMetadataReader
{
    private static readonly Guid MusicPropertiesFormat = new("56A3372E-CE9C-11D2-9F0E-006097C686F6");
    private static readonly Guid ShellPropertiesFormat = new("F29F85E0-4FF9-1068-AB91-08002B27B3D9");
    private static readonly Guid MediaPropertiesFormat = new("64440490-4C8B-11D1-8B70-080036B11A03");

    public static ShellAudioMetadata? TryRead(string path)
    {
        IPropertyStore? store = null;
        try
        {
            var iid = typeof(IPropertyStore).GUID;
            var result = SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, 0, ref iid, out store);
            if (result < 0 || store is null)
            {
                return null;
            }

            var title = ReadString(store, new PropertyKey(ShellPropertiesFormat, 2));
            var artist = ReadString(store, new PropertyKey(MusicPropertiesFormat, 2));
            var albumArtist = ReadString(store, new PropertyKey(MusicPropertiesFormat, 13));
            var album = ReadString(store, new PropertyKey(MusicPropertiesFormat, 4));
            var genre = ReadString(store, new PropertyKey(MusicPropertiesFormat, 11));
            var duration = ReadDuration(store, new PropertyKey(MediaPropertiesFormat, 3));
            return new ShellAudioMetadata(
                title ?? string.Empty,
                string.IsNullOrWhiteSpace(artist) ? albumArtist ?? string.Empty : artist,
                album ?? string.Empty,
                genre ?? string.Empty,
                duration);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (store is not null)
            {
                try
                {
                    Marshal.FinalReleaseComObject(store);
                }
                catch
                {
                }
            }
        }
    }

    private static string? ReadString(IPropertyStore store, PropertyKey key)
    {
        var localKey = key;
        var result = store.GetValue(ref localKey, out var value);
        if (result < 0)
        {
            return null;
        }

        try
        {
            return value.vt switch
            {
                31 => Marshal.PtrToStringUni(value.p),
                30 => Marshal.PtrToStringAnsi(value.p),
                8 => Marshal.PtrToStringBSTR(value.p),
                0x101F => JoinStringVector(value.pElems, value.cElems),
                0x101E => JoinAnsiStringVector(value.pElems, value.cElems),
                _ => null
            };
        }
        finally
        {
            PropVariantClear(ref value);
        }
    }

    private static TimeSpan ReadDuration(IPropertyStore store, PropertyKey key)
    {
        var localKey = key;
        var result = store.GetValue(ref localKey, out var value);
        if (result < 0)
        {
            return TimeSpan.Zero;
        }

        try
        {
            if (value.vt != 21)
            {
                return TimeSpan.Zero;
            }

            var ticks = value.p.ToInt64();
            if (ticks <= 0 || ticks > TimeSpan.TicksPerDay * 30)
            {
                return TimeSpan.Zero;
            }

            return TimeSpan.FromTicks(ticks);
        }
        finally
        {
            PropVariantClear(ref value);
        }
    }

    private static string? JoinStringVector(IntPtr strings, uint count)
    {
        if (strings == IntPtr.Zero || count == 0 || count > 256)
        {
            return null;
        }

        var parts = new List<string>((int)count);
        for (var index = 0; index < count; index++)
        {
            var part = Marshal.PtrToStringUni(Marshal.ReadIntPtr(strings, index * IntPtr.Size));
            if (!string.IsNullOrWhiteSpace(part))
            {
                parts.Add(part);
            }
        }

        return parts.Count == 0 ? null : string.Join("; ", parts);
    }

    private static string? JoinAnsiStringVector(IntPtr strings, uint count)
    {
        if (strings == IntPtr.Zero || count == 0 || count > 256)
        {
            return null;
        }

        var parts = new List<string>((int)count);
        for (var index = 0; index < count; index++)
        {
            var part = Marshal.PtrToStringAnsi(Marshal.ReadIntPtr(strings, index * IntPtr.Size));
            if (!string.IsNullOrWhiteSpace(part))
            {
                parts.Add(part);
            }
        }

        return parts.Count == 0 ? null : string.Join("; ", parts);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private readonly struct PropertyKey(Guid formatId, uint propertyId)
    {
        public readonly Guid FormatId = formatId;
        public readonly uint PropertyId = propertyId;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public IntPtr p;
        [FieldOffset(8)] public uint cElems;
        [FieldOffset(16)] public IntPtr pElems;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
        [PreserveSig] int Commit();
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHGetPropertyStoreFromParsingName(
        string path,
        IntPtr bindContext,
        uint flags,
        ref Guid iid,
        out IPropertyStore? store);

    [DllImport("ole32.dll", PreserveSig = false)]
    private static extern void PropVariantClear(ref PropVariant value);
}
