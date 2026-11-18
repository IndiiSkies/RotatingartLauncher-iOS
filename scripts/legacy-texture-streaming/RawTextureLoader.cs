using System.Buffers;
using System.Reflection;

namespace LegacyTextureStreaming;

public static class RawTextureLoader
{
    private const int UploadBudget = 512 * 1024;

    // LoadTexture closes the archive entry as soon as this method returns.
    // Finish reading it on the mod worker and wait for each graphics upload
    // before reusing the buffer.
    public static Task<TTexture> Load<TTexture>(object device, BinaryReader reader,
        Func<Func<TTexture>, Task<TTexture>> onGraphicsThread) where TTexture : class, IDisposable =>
        Task.FromResult(ReadBatches<TTexture>(device, reader, upload => onGraphicsThread(upload).GetAwaiter().GetResult()));

    public static TTexture LoadOnGraphicsThread<TTexture>(object device, Stream stream)
        where TTexture : class, IDisposable
    {
        using var reader = new BinaryReader(stream);
        return ReadBatches<TTexture>(device, reader, upload => upload());
    }

    private static TTexture ReadBatches<TTexture>(object device, BinaryReader reader,
        Func<Func<TTexture>, TTexture> onGraphicsThread) where TTexture : class, IDisposable
    {
        var version = reader.ReadInt32();
        if (version != 1)
            throw new InvalidDataException($"Unknown RawImg Format Version: {version}");

        var width = reader.ReadInt32();
        var height = reader.ReadInt32();
        if (width <= 0 || height <= 0 || width > UploadBudget / 4 ||
            (long)width * height > int.MaxValue / 4)
            throw new InvalidDataException($"Invalid RawImg dimensions: {width} x {height}");

        var rowBytes = width * 4;
        var batchRows = Math.Min(height, UploadBudget / rowBytes);
        var pixels = ArrayPool<byte>.Shared.Rent(rowBytes * batchRows);
        TTexture? texture = null;
        try
        {
            for (var y = 0; y < height; y += batchRows)
            {
                var rows = Math.Min(batchRows, height - y);
                var byteCount = rowBytes * rows;
                reader.BaseStream.ReadExactly(pixels, 0, byteCount);
                var top = y;
                texture = onGraphicsThread(() =>
                {
                    texture ??= TextureApi<TTexture>.Create(device, width, height);
                    TextureApi<TTexture>.Upload(texture, width, top, rows, pixels, byteCount);
                    return texture;
                });
            }
            return texture!;
        }
        catch
        {
            if (texture is { } failedTexture)
            {
                onGraphicsThread(() =>
                {
                    failedTexture.Dispose();
                    return failedTexture;
                });
            }
            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(pixels);
        }
    }

    // Bind the game-supplied FNA assembly once per load context.
    private static class TextureApi<TTexture>
    {
        private static readonly Type Texture = typeof(TTexture);
        private static readonly Type Rectangle = Texture.Assembly.GetType("Microsoft.Xna.Framework.Rectangle", true)!;
        private static readonly Type Device = Texture.Assembly.GetType("Microsoft.Xna.Framework.Graphics.GraphicsDevice", true)!;
        private static readonly ConstructorInfo TextureConstructor =
            Texture.GetConstructor([Device, typeof(int), typeof(int)])!;
        private static readonly ConstructorInfo RectangleConstructor =
            Rectangle.GetConstructor([typeof(int), typeof(int), typeof(int), typeof(int)])!;
        private static readonly MethodInfo SetPixels = Texture.GetMethods()
            .Single(method => method.Name == "SetData" && method.IsGenericMethodDefinition &&
                method.GetParameters().Length == 5).MakeGenericMethod(typeof(byte));

        public static TTexture Create(object device, int width, int height) =>
            (TTexture)TextureConstructor.Invoke([device, width, height]);

        public static void Upload(TTexture texture, int width, int y, int rows, byte[] pixels, int length)
        {
            var rectangle = RectangleConstructor.Invoke([0, y, width, rows]);
            SetPixels.Invoke(texture, [0, rectangle, pixels, 0, length]);
        }
    }
}
