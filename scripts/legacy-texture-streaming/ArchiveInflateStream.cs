using System.IO.Compression;

namespace LegacyTextureStreaming;

// Older mods check Position after attempting to consume a resource.
public sealed class ArchiveInflateStream(Stream source) : Stream
{
    private readonly DeflateStream inflater = new(source, CompressionMode.Decompress);
    private long position;

    public override bool CanRead => inflater.CanRead;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => position;
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        var read = inflater.Read(buffer, offset, count);
        position += read;
        return read;
    }

    public override int Read(Span<byte> buffer)
    {
        var read = inflater.Read(buffer);
        position += read;
        return read;
    }

    public override void Flush() => inflater.Flush();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            inflater.Dispose();
        base.Dispose(disposing);
    }
}
