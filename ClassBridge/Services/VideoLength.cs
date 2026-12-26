using System.Buffers.Binary;

namespace ClassBridge.Services;

// How long a video is, read from the file itself (MP4 and MOV, or WebM).
// Attendance asks for half of it, so the length must not come from the
// student's browser. 0 means the file does not say.
public static class VideoLength
{
    // A broken file must not keep the reader walking forever.
    private const int MaxElements = 10_000;
    private const long MaxSeconds = 24 * 60 * 60;

    public static int ReadSeconds(Stream video)
    {
        try
        {
            Span<byte> start = stackalloc byte[4];
            video.Position = 0;
            video.ReadExactly(start);

            var seconds = BinaryPrimitives.ReadUInt32BigEndian(start) == 0x1A45DFA3
                ? ReadWebM(video)
                : ReadMp4(video);

            return seconds > 0 && seconds <= MaxSeconds ? (int)Math.Ceiling(seconds) : 0;
        }
        catch (Exception exception) when (
            exception is EndOfStreamException or ArgumentException or OverflowException or InvalidDataException)
        {
            return 0;
        }
    }

    // ---- MP4 and MOV: boxes of [size][name][content] ----

    private static double ReadMp4(Stream video)
    {
        if (FindBox(video, 0, video.Length, "moov") is not { } movie)
        {
            return 0;
        }

        if (FindBox(video, movie.Start, movie.End, "mvhd") is not { } header)
        {
            return 0;
        }

        video.Position = header.Start;
        var version = ReadByte(video);
        video.Position += 3 + (version == 1 ? 16 : 8);
        var scale = ReadUInt(video, 4);
        var duration = ReadUInt(video, version == 1 ? 8 : 4);
        var unknown = version == 1 ? ulong.MaxValue : uint.MaxValue;

        // A file written in pieces keeps its length in a second place.
        if ((duration == 0 || duration == unknown) &&
            FindBox(video, movie.Start, movie.End, "mvex") is { } extends &&
            FindBox(video, extends.Start, extends.End, "mehd") is { } total)
        {
            video.Position = total.Start;
            var totalVersion = ReadByte(video);
            video.Position += 3;
            duration = ReadUInt(video, totalVersion == 1 ? 8 : 4);
        }

        return scale == 0 || duration == unknown ? 0 : (double)duration / scale;
    }

    private static (long Start, long End)? FindBox(Stream video, long from, long to, string name)
    {
        Span<byte> header = stackalloc byte[8];
        var position = from;

        for (var i = 0; i < MaxElements && position + 8 <= to; i++)
        {
            video.Position = position;
            video.ReadExactly(header);

            var size = (long)BinaryPrimitives.ReadUInt32BigEndian(header);
            var headerSize = 8;

            if (size == 1)
            {
                size = checked((long)ReadUInt(video, 8));
                headerSize = 16;
            }
            else if (size == 0)
            {
                size = to - position;
            }

            if (size < headerSize || size > to - position)
            {
                return null;
            }

            if (header[4] == name[0] && header[5] == name[1] && header[6] == name[2] && header[7] == name[3])
            {
                return (position + headerSize, position + size);
            }

            position += size;
        }

        return null;
    }

    // ---- WebM (Matroska): elements of [id][size][content] ----

    private const ulong Segment = 0x18538067;
    private const ulong SegmentInfo = 0x1549A966;
    private const ulong Cluster = 0x1F43B675;
    private const ulong TimecodeScale = 0x2AD7B1;
    private const ulong Duration = 0x4489;

    private static double ReadWebM(Stream video)
    {
        if (FindElement(video, 0, video.Length, Segment) is not { } segment ||
            FindElement(video, segment.Start, segment.End, SegmentInfo) is not { } info)
        {
            return 0;
        }

        // Nanoseconds in one tick.
        var scale = 1_000_000UL;

        if (FindElement(video, info.Start, info.End, TimecodeScale) is { } scaleAt)
        {
            video.Position = scaleAt.Start;
            scale = ReadUInt(video, (int)(scaleAt.End - scaleAt.Start));
        }

        if (FindElement(video, info.Start, info.End, Duration) is not { } durationAt)
        {
            return 0;
        }

        video.Position = durationAt.Start;
        var length = (int)(durationAt.End - durationAt.Start);
        var bits = ReadUInt(video, length);
        var ticks = length == 4
            ? BitConverter.UInt32BitsToSingle((uint)bits)
            : BitConverter.UInt64BitsToDouble(bits);

        return ticks * scale / 1_000_000_000d;
    }

    private static (long Start, long End)? FindElement(Stream video, long from, long to, ulong id)
    {
        var position = from;

        for (var i = 0; i < MaxElements && position < to; i++)
        {
            video.Position = position;
            var found = ReadVint(video, keepMarker: true, out _);
            var size = ReadVint(video, keepMarker: false, out var unknownSize);
            var start = video.Position;
            var end = unknownSize || size > (ulong)(to - start) ? to : start + (long)size;

            if (found == id)
            {
                return (start, end);
            }

            // The pictures begin: what describes the file comes before them.
            if (found == Cluster || unknownSize)
            {
                return null;
            }

            position = end;
        }

        return null;
    }

    private static ulong ReadVint(Stream video, bool keepMarker, out bool allOnes)
    {
        var first = ReadByte(video);
        var length = 1;
        var marker = 0x80;

        while (length <= 8 && (first & marker) == 0)
        {
            length++;
            marker >>= 1;
        }

        if (length > 8)
        {
            throw new InvalidDataException("Not a WebM file.");
        }

        ulong value = (ulong)(keepMarker ? first : first & (marker - 1));
        allOnes = (first & (marker - 1)) == marker - 1;

        for (var i = 1; i < length; i++)
        {
            var next = ReadByte(video);
            value = (value << 8) | (uint)next;
            allOnes &= next == 0xFF;
        }

        return value;
    }

    // ---- shared ----

    private static int ReadByte(Stream video)
    {
        var value = video.ReadByte();
        return value < 0 ? throw new EndOfStreamException() : value;
    }

    private static ulong ReadUInt(Stream video, int length)
    {
        if (length is < 1 or > 8)
        {
            throw new InvalidDataException("A number of the wrong size.");
        }

        ulong value = 0;

        for (var i = 0; i < length; i++)
        {
            value = (value << 8) | (uint)ReadByte(video);
        }

        return value;
    }
}
