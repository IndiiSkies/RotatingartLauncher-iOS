using LegacyTextureStreaming;
using Microsoft.Xna.Framework.Graphics;

internal static class UploadTests
{
    internal static void Run()
    {
        foreach (var dimensions in new[] { (17, 19), (513, 701) })
        {
            var (width, height) = dimensions;
            var pixels = new byte[width * height * 4];
            new Random(42).NextBytes(pixels);
            using var input = Image(width, height, pixels);
            using var reader = new BinaryReader(input);
            using var texture = RawTextureLoader.Load<UploadTexture>(new GraphicsDevice(), reader,
                upload => Task.FromResult(upload())).GetAwaiter().GetResult();
            if (!texture.Pixels.SequenceEqual(pixels) || texture.MaxUpload > 512 * 1024)
                throw new Exception("Chunked upload changed pixels or exceeded staging budget");
        }
        // A queued upload must own its pixels even after its archive stream closes.
        var pending = new TaskCompletionSource<UploadTexture>();
        Func<UploadTexture>? queued = null;
        var expected = Enumerable.Repeat((byte)173, 17 * 19 * 4).ToArray();
        Task<UploadTexture> task;
        using (var source = Image(17, 19, expected))
        using (var reader = new BinaryReader(source))
            task = RawTextureLoader.Load<UploadTexture>(new GraphicsDevice(), reader,
                upload => { queued = upload; return pending.Task; });
        using (var result = queued!())
        {
            pending.SetResult(result);
            if (!task.GetAwaiter().GetResult().Pixels.SequenceEqual(expected))
                throw new Exception("Queued upload lost pixels when archive closed");
        }
        // Repeated dispatcher failures must release every queue slot and buffer.
        for (var index = 0; index < 20; index++)
        {
            using var source = Image(17, 19, expected);
            using var reader = new BinaryReader(source);
            try
            {
                RawTextureLoader.Load<UploadTexture>(new GraphicsDevice(), reader,
                    _ => Task.FromException<UploadTexture>(new IOException("dispatcher failed")))
                    .GetAwaiter().GetResult();
                throw new Exception("Upload failure swallowed");
            }
            catch (IOException) { }
        }
        using var truncated = Image(513, 701, new byte[513 * 4 * 300]);
        var before = UploadTexture.Disposed;
        try
        {
            using var reader = new BinaryReader(truncated);
            RawTextureLoader.Load<UploadTexture>(new GraphicsDevice(), reader,
                upload => Task.FromResult(upload())).GetAwaiter().GetResult();
            throw new Exception("Truncated pixels accepted");
        }
        catch (EndOfStreamException) { }
        if (UploadTexture.Disposed != before + 1)
            throw new Exception("Partial GPU texture leaked after truncated input");
        Console.WriteLine("PASS: exact small/large texture pixels, bounded upload chunks, truncated-input cleanup.");
    }

    private static MemoryStream Image(int width, int height, byte[] pixels)
    {
        var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
        {
            writer.Write(1); writer.Write(width); writer.Write(height); writer.Write(pixels);
        }
        stream.Position = 0;
        return stream;
    }
}

namespace Microsoft.Xna.Framework
{
    public readonly record struct Rectangle(int X, int Y, int Width, int Height);
}

namespace Microsoft.Xna.Framework.Graphics
{
    public sealed class UploadTexture : IDisposable
    {
        public byte[] Pixels { get; }
        public int MaxUpload { get; private set; }
        public static int Disposed;
        public UploadTexture(GraphicsDevice device, int width, int height) => Pixels = new byte[width * height * 4];
        public void SetData<T>(int level, Microsoft.Xna.Framework.Rectangle? rectangle, T[] data, int start, int count)
        {
            var area = rectangle!.Value;
            MaxUpload = Math.Max(MaxUpload, count);
            ((byte[])(object)data).AsSpan(start, count).CopyTo(Pixels.AsSpan(area.Y * area.Width * 4));
        }
        public void Dispose() => Disposed++;
    }
}
