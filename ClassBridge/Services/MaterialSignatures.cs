namespace ClassBridge.Services;

// Checks a lesson material's first bytes against the format its extension
// claims, so a renamed executable can't be uploaded as a "PDF".
public static class MaterialSignatures
{
    private static readonly byte[] Pdf = "%PDF"u8.ToArray();
    private static readonly byte[] Ole = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1]; // .doc .xls .ppt
    private static readonly byte[] Zip = [0x50, 0x4B, 0x03, 0x04];                          // .docx .xlsx .pptx
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] Ebml = [0x1A, 0x45, 0xDF, 0xA3];                         // .webm .mkv
    private static readonly byte[] Riff = "RIFF"u8.ToArray();
    private static readonly byte[] Avi = "AVI "u8.ToArray();

    // Box types a QuickTime/MP4 file can start with (bytes 4-7).
    private static readonly string[] IsoBoxes = ["ftyp", "moov", "mdat", "wide", "free", "skip", "pnot"];

    public static bool Matches(string extension, ReadOnlySpan<byte> header) =>
        extension.ToLowerInvariant() switch
        {
            ".pdf" => header.StartsWith(Pdf),
            ".doc" or ".xls" or ".ppt" => header.StartsWith(Ole),
            ".docx" or ".xlsx" or ".pptx" => header.StartsWith(Zip),
            ".png" => header.StartsWith(Png),
            ".jpg" or ".jpeg" => header.StartsWith(Jpeg),
            ".webm" or ".mkv" => header.StartsWith(Ebml),
            ".avi" => header.Length >= 12 && header.StartsWith(Riff) && header[8..12].SequenceEqual(Avi),
            ".mp4" or ".m4v" or ".mov" => IsIsoMedia(header),
            ".txt" => LooksLikeText(header),
            _ => false
        };

    private static bool IsIsoMedia(ReadOnlySpan<byte> header)
    {
        if (header.Length < 8) return false;
        var box = System.Text.Encoding.ASCII.GetString(header[4..8]);
        return IsoBoxes.Contains(box);
    }

    private static bool LooksLikeText(ReadOnlySpan<byte> header)
    {
        // UTF-16 text legitimately contains zero bytes.
        if (header.StartsWith(new byte[] { 0xFF, 0xFE }) || header.StartsWith(new byte[] { 0xFE, 0xFF }))
        {
            return true;
        }

        // Executables start with "MZ" (Windows) or 0x7F "ELF" (Linux).
        if (header.StartsWith("MZ"u8) || header.StartsWith(new byte[] { 0x7F, 0x45, 0x4C, 0x46 }))
        {
            return false;
        }

        // Plain text (ASCII / UTF-8) has no zero bytes.
        return !header.Contains((byte)0);
    }
}

// Reads a few already-consumed bytes first, then the rest of the original
// stream. Read-only and forward-only, which is all the file store needs.
public sealed class PrefixedStream(ReadOnlyMemory<byte> prefix, Stream inner) : Stream
{
    private ReadOnlyMemory<byte> _prefix = prefix;

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) =>
        Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        if (!_prefix.IsEmpty)
        {
            var n = Math.Min(buffer.Length, _prefix.Length);
            _prefix.Span[..n].CopyTo(buffer);
            _prefix = _prefix[n..];
            return n;
        }

        return inner.Read(buffer);
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (!_prefix.IsEmpty)
        {
            var n = Math.Min(buffer.Length, _prefix.Length);
            _prefix[..n].CopyTo(buffer);
            _prefix = _prefix[n..];
            return n;
        }

        return await inner.ReadAsync(buffer, cancellationToken);
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    // The caller owns the inner stream.
}
