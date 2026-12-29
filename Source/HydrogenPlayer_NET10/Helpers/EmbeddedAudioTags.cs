using System.Buffers.Binary;
using System.Text;

namespace HydrogenPlayer.Helpers;

internal sealed record EmbeddedAudioTags(byte[]? AlbumArt, string? Lyrics);

internal static class EmbeddedAudioTagsReader
{
    private const int MaxTagBytes = 64 * 1024 * 1024;
    private const int MaxImageBytes = 16 * 1024 * 1024;
    private const int MaxOggPacketBytes = 32 * 1024 * 1024;
    private const int MaxBase64Chars = 32 * 1024 * 1024;
    private const int MaxMp4Depth = 6;

    private static readonly EmbeddedAudioTags Empty = new(null, null);

    public static EmbeddedAudioTags Read(string path)
    {
        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                4096,
                FileOptions.RandomAccess);
            if (stream.Length < 4)
            {
                return Empty;
            }

            Span<byte> header = stackalloc byte[12];
            var headerLength = stream.ReadAtLeast(header, 12, throwOnEndOfStream: false);

            if (headerLength >= 10 && header[0] == (byte)'I' && header[1] == (byte)'D' && header[2] == (byte)'3')
            {
                stream.Position = 10;
                return ReadId3(stream, header[..10], stream.Length - 10);
            }

            if (headerLength >= 4 && header[0] == (byte)'f' && header[1] == (byte)'L' && header[2] == (byte)'a' && header[3] == (byte)'C')
            {
                stream.Position = 4;
                return ReadFlac(stream);
            }

            if (headerLength >= 4 && header[0] == (byte)'O' && header[1] == (byte)'g' && header[2] == (byte)'g' && header[3] == (byte)'S')
            {
                stream.Position = 0;
                return ReadOgg(stream);
            }

            if (headerLength >= 4 && header[0] == (byte)'R' && header[1] == (byte)'I' && header[2] == (byte)'F' && header[3] == (byte)'F')
            {
                stream.Position = 0;
                return ReadChunked(stream, bigEndian: false);
            }

            if (headerLength >= 4 && header[0] == (byte)'F' && header[1] == (byte)'O' && header[2] == (byte)'R' && header[3] == (byte)'M')
            {
                stream.Position = 0;
                return ReadChunked(stream, bigEndian: true);
            }

            if (headerLength >= 8 &&
                (IsFourCc(header.Slice(4, 4), "ftyp") || IsMp4TopLevelType(header.Slice(4, 4))))
            {
                stream.Position = 0;
                return ReadMp4(stream);
            }
        }
        catch
        {
        }

        return Empty;
    }

    // ---------------------------------------------------------------- ID3v2

    private static EmbeddedAudioTags ReadId3(Stream stream, ReadOnlySpan<byte> header, long available)
    {
        if (header.Length < 10 ||
            header[0] != (byte)'I' || header[1] != (byte)'D' || header[2] != (byte)'3')
        {
            return Empty;
        }

        var version = header[3];
        if (version is < 2 or > 4)
        {
            return Empty;
        }

        var flags = header[5];
        var declaredSize = Synchsafe(header[6..10]);
        if (declaredSize <= 0 || declaredSize > MaxTagBytes || available <= 0)
        {
            return Empty;
        }

        var tagSize = (int)Math.Min(declaredSize, Math.Min(available, MaxTagBytes));
        if (tagSize < 10)
        {
            return Empty;
        }

        var data = new byte[tagSize];
        var dataLength = stream.ReadAtLeast(data, tagSize, throwOnEndOfStream: false);
        if (dataLength < 10)
        {
            return Empty;
        }

        byte[]? art = null;
        string? lyrics = null;
        var position = 0;

        // Skip the extended header when present (ID3v2.3/2.4 only).
        if ((flags & 0x40) != 0 && version >= 3)
        {
            if (version == 3)
            {
                var extendedSize = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(0, 4));
                if (extendedSize is < 6 or > int.MaxValue - 4 || extendedSize + 4 > dataLength)
                {
                    return Empty;
                }

                position = (int)extendedSize + 4;
            }
            else
            {
                var extendedSize = Synchsafe(data.AsSpan(0, 4));
                if (extendedSize is < 6 or > 0x0FFFFFFF || extendedSize > dataLength)
                {
                    return Empty;
                }

                position = extendedSize;
            }
        }

        while (position < dataLength)
        {
            if (version == 2)
            {
                if (position + 6 > dataLength)
                {
                    break;
                }

                var id = Encoding.ASCII.GetString(data, position, 3);
                if (!id.All(char.IsLetterOrDigit))
                {
                    break;
                }

                var size = (data[position + 3] << 16) | (data[position + 4] << 8) | data[position + 5];
                if (size <= 0 || size > dataLength - position - 6)
                {
                    break;
                }

                var body = position + 6;
                if (id == "PIC" && art is null)
                {
                    art = ReadPic22(data, body, size);
                }
                else if (id == "ULT" && lyrics is null)
                {
                    lyrics = ReadTextFrame22(data, body, size);
                }

                position = body + size;
                continue;
            }

            if (position + 10 > dataLength)
            {
                break;
            }

            var frameId = Encoding.ASCII.GetString(data, position, 4);
            if (!frameId.All(char.IsLetterOrDigit))
            {
                break;
            }

            var frameSize = version == 4
                ? Synchsafe(data.AsSpan(position + 4, 4))
                : checked((int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(position + 4, 4)));
            if (frameSize <= 0 || frameSize > dataLength - position - 10)
            {
                break;
            }

            var frameBody = position + 10;
            if (frameId == "APIC" && art is null)
            {
                art = ReadApic(data, frameBody, frameSize);
            }
            else if (frameId == "USLT" && lyrics is null)
            {
                lyrics = ReadUslt(data, frameBody, frameSize);
            }

            position = frameBody + frameSize;
        }

        return new EmbeddedAudioTags(art, lyrics);
    }

    private static byte[]? ReadApic(byte[] data, int start, int length)
    {
        var end = start + length;
        if (length < 4)
        {
            return null;
        }

        var encoding = data[start];
        var position = start + 1;
        var mimeEnd = Array.IndexOf(data, (byte)0, position, end - position);
        if (mimeEnd < 0 || mimeEnd + 2 >= end)
        {
            return null;
        }

        position = mimeEnd + 2;
        var terminator = FindTerminator(data, position, end, encoding);
        if (terminator < 0)
        {
            return null;
        }

        var imageStart = terminator + TerminatorLength(encoding);
        if (imageStart >= end)
        {
            return null;
        }

        var image = data.AsSpan(imageStart, end - imageStart).ToArray();
        return image.Length is > 0 and <= MaxImageBytes ? image : null;
    }

    private static byte[]? ReadPic22(byte[] data, int start, int length)
    {
        // encoding(1), image format(3), picture type(1), description, data
        var end = start + length;
        if (length < 6)
        {
            return null;
        }

        var encoding = data[start];
        var format = Encoding.ASCII.GetString(data, start + 1, 3);
        if (format == "-->")
        {
            // Linked picture, not embedded data.
            return null;
        }

        var position = start + 5;
        var terminator = FindTerminator(data, position, end, encoding);
        if (terminator < 0)
        {
            return null;
        }

        var imageStart = terminator + TerminatorLength(encoding);
        if (imageStart >= end)
        {
            return null;
        }

        var image = data.AsSpan(imageStart, end - imageStart).ToArray();
        return image.Length is > 0 and <= MaxImageBytes ? image : null;
    }

    private static string? ReadUslt(byte[] data, int start, int length)
    {
        var end = start + length;
        if (length < 6)
        {
            return null;
        }

        var encoding = data[start];
        var position = start + 4;
        var terminator = FindTerminator(data, position, end, encoding);
        if (terminator < 0)
        {
            return null;
        }

        var textStart = terminator + TerminatorLength(encoding);
        return textStart >= end ? null : DecodeText(data.AsSpan(textStart, end - textStart), encoding).Trim('\0', '\uFEFF').Trim();
    }

    private static string? ReadTextFrame22(byte[] data, int start, int length)
    {
        // encoding(1), language(3), content descriptor, text
        var end = start + length;
        if (length < 5)
        {
            return null;
        }

        var encoding = data[start];
        var position = start + 4;
        var terminator = FindTerminator(data, position, end, encoding);
        if (terminator < 0)
        {
            return null;
        }

        var textStart = terminator + TerminatorLength(encoding);
        if (textStart >= end)
        {
            return null;
        }

        var text = DecodeText(data.AsSpan(textStart, end - textStart), encoding).Trim('\0', '\uFEFF').Trim();
        return text.Length > 0 ? text : null;
    }

    // ------------------------------------------------------------------ FLAC

    private static EmbeddedAudioTags ReadFlac(Stream stream)
    {
        byte[]? art = null;
        string? lyrics = null;
        Span<byte> header = stackalloc byte[4];
        while (stream.ReadAtLeast(header, 4, throwOnEndOfStream: false) == 4)
        {
            var isLast = (header[0] & 0x80) != 0;
            var type = header[0] & 0x7F;
            var length = (header[1] << 16) | (header[2] << 8) | header[3];
            if (type is 6 or 4 && length > 0 && length <= MaxTagBytes)
            {
                var block = new byte[length];
                stream.ReadExactly(block);
                if (type == 6)
                {
                    art ??= ReadFlacPicture(block);
                }
                else
                {
                    ReadVorbisComments(block, 0, ref art, ref lyrics);
                }
            }
            else
            {
                stream.Seek(length, SeekOrigin.Current);
            }

            if (isLast)
            {
                break;
            }
        }

        return new EmbeddedAudioTags(art, lyrics);
    }

    private static byte[]? ReadFlacPicture(byte[] block)
    {
        var position = 4;
        if (block.Length < 32)
        {
            return null;
        }

        var mimeLength = ReadUInt32BigEndian(block, ref position);
        if (mimeLength > block.Length - position)
        {
            return null;
        }

        position += (int)mimeLength;
        var descriptionLength = ReadUInt32BigEndian(block, ref position);
        if (descriptionLength > block.Length - position)
        {
            return null;
        }

        position += (int)descriptionLength;
        if (block.Length - position < 20)
        {
            return null;
        }

        position += 16;
        var dataLength = ReadUInt32BigEndian(block, ref position);
        if (dataLength == 0 || dataLength > MaxImageBytes || dataLength > block.Length - position)
        {
            return null;
        }

        return block.AsSpan(position, (int)dataLength).ToArray();
    }

    // --------------------------------------------------------- Vorbis comments

    private static void ReadVorbisComments(byte[] block, int start, ref byte[]? art, ref string? lyrics)
    {
        var position = start;
        if (block.Length - position < 8)
        {
            return;
        }

        var vendorLength = BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(position, 4));
        position += 4;
        if (vendorLength > (uint)(block.Length - position))
        {
            return;
        }

        position += (int)vendorLength;
        if (block.Length - position < 4)
        {
            return;
        }

        var commentCount = BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(position, 4));
        position += 4;
        for (var index = 0u; index < commentCount && block.Length - position >= 4; index++)
        {
            var length = BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(position, 4));
            position += 4;
            if (length > (uint)(block.Length - position))
            {
                break;
            }

            var comment = Encoding.UTF8.GetString(block, position, (int)length);
            position += (int)length;
            var separator = comment.IndexOf('=');
            if (separator <= 0)
            {
                continue;
            }

            var key = comment[..separator].Trim().ToUpperInvariant();
            var value = comment[(separator + 1)..];
            switch (key)
            {
                case "METADATA_BLOCK_PICTURE":
                case "COVERART":
                    if (art is null)
                    {
                        var decoded = DecodeBase64(value);
                        if (decoded is not null)
                        {
                            if (key == "METADATA_BLOCK_PICTURE")
                            {
                                art = ReadFlacPicture(decoded);
                            }
                            else if (decoded.Length is > 0 and <= MaxImageBytes)
                            {
                                art = decoded;
                            }
                        }
                    }

                    break;
                case "LYRICS":
                case "UNSYNCEDLYRICS":
                case "SYNCEDLYRICS":
                    if (lyrics is null)
                    {
                        var text = value.Trim();
                        if (text.Length > 0)
                        {
                            lyrics = text;
                        }
                    }

                    break;
            }
        }
    }

    private static byte[]? DecodeBase64(string value)
    {
        try
        {
            var trimmed = value.Trim();
            if (trimmed.Length == 0 || trimmed.Length > MaxBase64Chars)
            {
                return null;
            }

            var builder = new StringBuilder(trimmed.Length);
            foreach (var character in trimmed)
            {
                if (!char.IsWhiteSpace(character))
                {
                    builder.Append(character);
                }
            }

            var bytes = Convert.FromBase64String(builder.ToString());
            return bytes.Length is > 0 and <= MaxTagBytes ? bytes : null;
        }
        catch
        {
            return null;
        }
    }

    // ------------------------------------------------------------------- Ogg

    private sealed class OggStreamState
    {
        public int PacketIndex;
        public int Codec;
        public MemoryStream? Packet;
    }

    private static EmbeddedAudioTags ReadOgg(Stream stream)
    {
        byte[]? art = null;
        string? lyrics = null;
        var states = new Dictionary<uint, OggStreamState>();
        var pageHeader = new byte[27];
        try
        {
            while (stream.Position + 27 <= stream.Length)
            {
                if (stream.ReadAtLeast(pageHeader, 27, throwOnEndOfStream: false) < 27)
                {
                    break;
                }

                if (pageHeader[0] != (byte)'O' || pageHeader[1] != (byte)'g' ||
                    pageHeader[2] != (byte)'g' || pageHeader[3] != (byte)'S')
                {
                    break;
                }

                var serial = BinaryPrimitives.ReadUInt32LittleEndian(pageHeader.AsSpan(14, 4));
                int segmentCount = pageHeader[26];
                var lacing = new byte[segmentCount];
                if (stream.ReadAtLeast(lacing, segmentCount, throwOnEndOfStream: false) < segmentCount)
                {
                    break;
                }

                var dataLength = 0;
                for (var index = 0; index < segmentCount; index++)
                {
                    dataLength += lacing[index];
                }

                var pageData = new byte[dataLength];
                if (dataLength > 0 && stream.ReadAtLeast(pageData, dataLength, throwOnEndOfStream: false) < dataLength)
                {
                    break;
                }

                if (!states.TryGetValue(serial, out var state))
                {
                    state = new OggStreamState();
                    states[serial] = state;
                }

                var dataPosition = 0;
                var completedComment = false;
                for (var index = 0; index < segmentCount; index++)
                {
                    int length = lacing[index];
                    if (state.PacketIndex <= 1 && state.Packet is null)
                    {
                        state.Packet = new MemoryStream();
                    }

                    if (state.Packet is not null && state.PacketIndex <= 1)
                    {
                        if (state.Packet.Length + length > MaxOggPacketBytes)
                        {
                            state.Packet.Dispose();
                            state.Packet = null;
                            state.PacketIndex = 2;
                        }
                        else
                        {
                            state.Packet.Write(pageData, dataPosition, length);
                        }
                    }

                    dataPosition += length;
                    if (length == 255)
                    {
                        continue;
                    }

                    var packet = state.Packet;
                    state.Packet = null;
                    var packetIndex = state.PacketIndex;
                    state.PacketIndex = packetIndex + 1;
                    if (packet is null)
                    {
                        continue;
                    }

                    using (packet)
                    {
                        if (packetIndex == 0)
                        {
                            var bytes = packet.ToArray();
                            if (bytes.Length >= 7 && bytes[0] == 0x01 &&
                                bytes[1] == (byte)'v' && bytes[2] == (byte)'o' && bytes[3] == (byte)'r' &&
                                bytes[4] == (byte)'b' && bytes[5] == (byte)'i' && bytes[6] == (byte)'s')
                            {
                                state.Codec = 1;
                            }
                            else if (bytes.Length >= 8 && IsAscii(bytes, 0, "OpusHead"))
                            {
                                state.Codec = 2;
                            }
                        }
                        else if (packetIndex == 1)
                        {
                            var bytes = packet.ToArray();
                            if (state.Codec == 1 && bytes.Length >= 7 && bytes[0] == 0x03 &&
                                IsAscii(bytes, 1, "vorbis"))
                            {
                                ReadVorbisComments(bytes, 7, ref art, ref lyrics);
                                completedComment = true;
                            }
                            else if (state.Codec == 2 && bytes.Length >= 8 && IsAscii(bytes, 0, "OpusTags"))
                            {
                                ReadVorbisComments(bytes, 8, ref art, ref lyrics);
                                completedComment = true;
                            }
                        }
                    }
                }

                if (completedComment)
                {
                    break;
                }
            }
        }
        catch
        {
            // Keep any tags parsed before the malformed page.
        }

        return new EmbeddedAudioTags(art, lyrics);
    }

    // ------------------------------------------------------------------- MP4

    private static EmbeddedAudioTags ReadMp4(Stream stream)
    {
        byte[]? art = null;
        string? lyrics = null;
        try
        {
            ParseMp4Boxes(stream, 0, stream.Length, 0, ref art, ref lyrics);
        }
        catch
        {
        }

        return new EmbeddedAudioTags(art, lyrics);
    }

    private static void ParseMp4Boxes(Stream stream, long start, long end, int depth, ref byte[]? art, ref string? lyrics)
    {
        if (depth > MaxMp4Depth || start < 0 || end > stream.Length || end - start < 8)
        {
            return;
        }

        var position = start;
        while (position + 8 <= end && (art is null || lyrics is null))
        {
            if (!TryReadMp4BoxHeader(stream, position, end, out var payload, out var boxEnd, out var type))
            {
                break;
            }

            if (IsFourCc(type, "moov") || IsFourCc(type, "udta"))
            {
                ParseMp4Boxes(stream, payload, boxEnd, depth + 1, ref art, ref lyrics);
            }
            else if (IsFourCc(type, "meta"))
            {
                var childStart = payload;
                if (boxEnd - payload >= 12)
                {
                    var probe = new byte[12];
                    stream.Position = payload;
                    if (stream.ReadAtLeast(probe, 12, throwOnEndOfStream: false) == 12)
                    {
                        // Standard MP4 meta is a full box: 4 bytes of
                        // version/flags before the first child box. QuickTime
                        // sometimes writes meta without them; detect both.
                        if (IsMetaChildType(probe.AsSpan(8, 4)))
                        {
                            childStart = payload + 4;
                        }
                        else if (IsMetaChildType(probe.AsSpan(4, 4)))
                        {
                            childStart = payload;
                        }
                        else
                        {
                            childStart = payload + 4;
                        }
                    }
                    else
                    {
                        childStart = payload + 4;
                    }
                }
                else
                {
                    childStart = payload + 4;
                }

                ParseMp4Boxes(stream, childStart, boxEnd, depth + 1, ref art, ref lyrics);
            }
            else if (IsFourCc(type, "ilst"))
            {
                ReadMp4Ilst(stream, payload, boxEnd, ref art, ref lyrics);
            }

            position = boxEnd;
        }
    }

    private static void ReadMp4Ilst(Stream stream, long start, long end, ref byte[]? art, ref string? lyrics)
    {
        var position = start;
        while (position + 8 <= end)
        {
            if (!TryReadMp4BoxHeader(stream, position, end, out var payload, out var boxEnd, out var type))
            {
                break;
            }

            var isCover = IsFourCc(type, "covr");
            var isLyrics = type.Length == 4 && type[0] == 0xA9 &&
                           type[1] == (byte)'l' && type[2] == (byte)'y' && type[3] == (byte)'r';
            if (isCover || isLyrics)
            {
                ReadMp4Data(stream, payload, boxEnd, isCover, ref art, ref lyrics);
            }

            position = boxEnd;
        }
    }

    private static void ReadMp4Data(Stream stream, long start, long end, bool isCover, ref byte[]? art, ref string? lyrics)
    {
        var position = start;
        while (position + 8 <= end)
        {
            if (!TryReadMp4BoxHeader(stream, position, end, out var payload, out var boxEnd, out var type))
            {
                break;
            }

            if (IsFourCc(type, "data") && boxEnd - payload > 8)
            {
                var prefix = new byte[8];
                stream.Position = payload;
                if (stream.ReadAtLeast(prefix, 8, throwOnEndOfStream: false) == 8)
                {
                    var dataType = BinaryPrimitives.ReadUInt32BigEndian(prefix.AsSpan(0, 4));
                    var valueStart = payload + 8;
                    var valueLength = boxEnd - valueStart;
                    if (isCover && art is null && dataType != 1 && valueLength is > 0 and <= MaxImageBytes)
                    {
                        var image = new byte[valueLength];
                        stream.Position = valueStart;
                        if (stream.ReadAtLeast(image, (int)valueLength, throwOnEndOfStream: false) == valueLength)
                        {
                            art = image;
                        }
                    }
                    else if (!isCover && lyrics is null && valueLength is > 0 and <= MaxImageBytes)
                    {
                        var text = new byte[valueLength];
                        stream.Position = valueStart;
                        if (stream.ReadAtLeast(text, (int)valueLength, throwOnEndOfStream: false) == valueLength)
                        {
                            var decoded = (dataType == 2 ? Encoding.BigEndianUnicode : Encoding.UTF8)
                                .GetString(text)
                                .Trim('\0', '\uFEFF')
                                .Trim();
                            if (decoded.Length > 0)
                            {
                                lyrics = decoded;
                            }
                        }
                    }
                }
            }

            position = boxEnd;
        }
    }

    private static bool TryReadMp4BoxHeader(Stream stream, long position, long end,
        out long payload, out long boxEnd, out byte[] type)
    {
        payload = 0;
        boxEnd = 0;
        type = Array.Empty<byte>();
        if (position + 8 > end)
        {
            return false;
        }

        stream.Position = position;
        var header = new byte[16];
        if (stream.ReadAtLeast(header.AsSpan(0, 8), 8, throwOnEndOfStream: false) < 8)
        {
            return false;
        }

        long size = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(0, 4));
        var headerSize = 8;
        if (size == 1)
        {
            if (stream.ReadAtLeast(header.AsSpan(8, 8), 8, throwOnEndOfStream: false) < 8)
            {
                return false;
            }

            var largeSize = BinaryPrimitives.ReadUInt64BigEndian(header.AsSpan(8, 8));
            if (largeSize > long.MaxValue)
            {
                return false;
            }

            size = (long)largeSize;
            headerSize = 16;
        }
        else if (size == 0)
        {
            size = end - position;
        }

        if (size < headerSize || size > end - position)
        {
            return false;
        }

        payload = position + headerSize;
        boxEnd = position + size;
        type = header.AsSpan(4, 4).ToArray();
        return true;
    }

    // --------------------------------------------------------- WAV / AIFF

    private static EmbeddedAudioTags ReadChunked(Stream stream, bool bigEndian)
    {
        var header = new byte[12];
        stream.Position = 0;
        if (stream.ReadAtLeast(header, 12, throwOnEndOfStream: false) < 12)
        {
            return Empty;
        }

        var position = 12L;
        var length = stream.Length;
        var chunkHeader = new byte[8];
        Span<byte> id3Header = stackalloc byte[10];
        while (position + 8 <= length)
        {
            stream.Position = position;
            if (stream.ReadAtLeast(chunkHeader, 8, throwOnEndOfStream: false) < 8)
            {
                break;
            }

            var chunkId = chunkHeader.AsSpan(0, 4);
            long size = bigEndian
                ? BinaryPrimitives.ReadUInt32BigEndian(chunkHeader.AsSpan(4, 4))
                : BinaryPrimitives.ReadUInt32LittleEndian(chunkHeader.AsSpan(4, 4));
            long payload = position + 8;
            if (payload + size > length)
            {
                break;
            }

            if ((chunkId[0] == (byte)'I' && chunkId[1] == (byte)'D' && chunkId[2] == (byte)'3' &&
                 chunkId[3] == (byte)' ') ||
                (chunkId[0] == (byte)'i' && chunkId[1] == (byte)'d' && chunkId[2] == (byte)'3' &&
                 chunkId[3] == (byte)' '))
            {
                if (size >= 10)
                {
                    stream.Position = payload;
                    if (stream.ReadAtLeast(id3Header, 10, throwOnEndOfStream: false) == 10 &&
                        id3Header[0] == (byte)'I' && id3Header[1] == (byte)'D' && id3Header[2] == (byte)'3')
                    {
                        return ReadId3(stream, id3Header, size - 10);
                    }
                }
            }

            position = payload + size + (size & 1);
        }

        return Empty;
    }

    // -------------------------------------------------------------- helpers

    private static int FindTerminator(byte[] data, int start, int end, byte encoding)
    {
        if (encoding is 1 or 2)
        {
            for (var index = start; index + 1 < end; index += 2)
            {
                if (data[index] == 0 && data[index + 1] == 0)
                {
                    return index;
                }
            }
        }
        else
        {
            for (var index = start; index < end; index++)
            {
                if (data[index] == 0)
                {
                    return index;
                }
            }
        }

        return -1;
    }

    private static int TerminatorLength(byte encoding) => encoding is 1 or 2 ? 2 : 1;

    private static string DecodeText(ReadOnlySpan<byte> data, byte encoding)
    {
        var text = encoding switch
        {
            1 => Encoding.Unicode.GetString(data),
            2 => Encoding.BigEndianUnicode.GetString(data),
            3 => Encoding.UTF8.GetString(data),
            _ => Encoding.Latin1.GetString(data)
        };
        return text.TrimEnd('\0');
    }

    private static int Synchsafe(ReadOnlySpan<byte> bytes) =>
        ((bytes[0] & 0x7F) << 21) |
        ((bytes[1] & 0x7F) << 14) |
        ((bytes[2] & 0x7F) << 7) |
        (bytes[3] & 0x7F);

    private static uint ReadUInt32BigEndian(byte[] data, ref int position)
    {
        var value = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(position, 4));
        position += 4;
        return value;
    }

    private static bool IsFourCc(ReadOnlySpan<byte> type, string fourCc) =>
        type.Length == 4 &&
        type[0] == (byte)fourCc[0] &&
        type[1] == (byte)fourCc[1] &&
        type[2] == (byte)fourCc[2] &&
        type[3] == (byte)fourCc[3];

    private static bool IsAscii(byte[] data, int start, string value)
    {
        if (data.Length - start < value.Length)
        {
            return false;
        }

        for (var index = 0; index < value.Length; index++)
        {
            if (data[start + index] != (byte)value[index])
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsMp4TopLevelType(ReadOnlySpan<byte> type) =>
        IsFourCc(type, "ftyp") || IsFourCc(type, "moov") || IsFourCc(type, "free") ||
        IsFourCc(type, "skip") || IsFourCc(type, "wide") || IsFourCc(type, "mdat") ||
        IsFourCc(type, "uuid") || IsFourCc(type, "styp");

    private static bool IsMetaChildType(ReadOnlySpan<byte> type) =>
        IsFourCc(type, "hdlr") || IsFourCc(type, "ilst") || IsFourCc(type, "keys") ||
        IsFourCc(type, "free") || IsFourCc(type, "mhdr") || IsFourCc(type, "ID32") ||
        IsFourCc(type, "ctry") || IsFourCc(type, "lang") || IsFourCc(type, "dinf");
}
