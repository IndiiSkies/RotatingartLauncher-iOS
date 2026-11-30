using System.Buffers;
using System.Reflection;

namespace LegacyTextureStreaming;

public static class VanillaTextures<T> where T : class, IDisposable
{
    [ThreadStatic] private static bool materializing;
    private static readonly Type Texture = typeof(T);
    private static readonly Type Reader = Texture.Assembly.GetType("Microsoft.Xna.Framework.Content.ContentReader", true)!;
    private static readonly Type Manager = Texture.Assembly.GetType("Microsoft.Xna.Framework.Content.ContentManager", true)!;
    private static readonly Type Device = Texture.Assembly.GetType("Microsoft.Xna.Framework.Graphics.GraphicsDevice", true)!;
    private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly ConstructorInfo Create = Texture.GetConstructor([Device, typeof(int), typeof(int), typeof(Action)])!;
    private static readonly MethodInfo Adopt = Texture.GetMethod("AdoptDeferredTexture")!;
    private static readonly MethodInfo ReadAsset = Manager.GetMethod("ReadAsset", Flags)!.MakeGenericMethod(Texture);
    private static readonly MethodInfo GetDevice = Manager.GetMethod("GetGraphicsDevice", Flags)!;
    private static readonly PropertyInfo AssetName = Reader.GetProperty("AssetName", Flags)!;
    private static readonly PropertyInfo ContentManager = Reader.GetProperty("ContentManager", Flags)!;
    private static readonly MethodInfo OpenStream = Manager.GetMethod("OpenStream", Flags)!;
    private static readonly MethodInfo DecodeXnb = Manager.GetMethod("GetContentReaderFromXnb", Flags)!;
    private static readonly Type TextureReader = Texture.Assembly.GetType("Microsoft.Xna.Framework.Content.Texture2DReader", true)!;
    private static readonly MethodInfo ReadTexture = TextureReader.GetMethod("Read", Flags, [Reader, Texture])!;

    public static T? TryRead(object input, T? existing)
    {
        if (!OperatingSystem.IsIOS()) return null;
        return TryReadCore(input, existing);
    }

    private static T? TryReadCore(object input, T? existing)
    {
        if (materializing || existing is not null) return null;
        var asset = (string)AssetName.GetValue(input)!;
        var normalized = asset.Replace('\\', '/');
        // Underground backgrounds are assembled into offscreen layers while
        // batches are being submitted. Keep their upload on ContentManager's
        // normal loading path rather than materializing inside sampler binding.
        if (normalized.StartsWith("Images/Background_", StringComparison.OrdinalIgnoreCase)) return null;
        var fontPage = normalized.StartsWith("Fonts/", StringComparison.OrdinalIgnoreCase);
        if (!fontPage && !normalized.StartsWith("Images/", StringComparison.OrdinalIgnoreCase)) return null;
        var reader = (BinaryReader)input;
        var version = (int)Reader.GetField("version", Flags)!.GetValue(input)!;
        if (version < 5) return null;
        var payloadOffset = reader.BaseStream.Position;
        _ = reader.ReadInt32(); // Surface format is restored from the materialized texture.
        var width = reader.ReadInt32(); var height = reader.ReadInt32(); var levels = reader.ReadInt32();
        if (width <= 0 || height <= 0 || levels <= 0 || levels > 32)
            throw new InvalidDataException($"Invalid XNB texture: {asset}");
        var scratch = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            for (var level = 0; level < levels; level++)
            {
                var length = reader.ReadInt32();
                if (length < 0) throw new InvalidDataException("Negative XNB mip length");
                while (length > 0)
                {
                    var count = Math.Min(length, scratch.Length);
                    reader.BaseStream.ReadExactly(scratch, 0, count);
                    length -= count;
                }
            }
        }
        finally { ArrayPool<byte>.Shared.Return(scratch); }
        var content = ContentManager.GetValue(input)!;
        var device = GetDevice.Invoke(content, null)!;
        T? target = null;
        Action upload = () =>
        {
            if ((bool)Texture.GetProperty("IsDisposed")!.GetValue(target)!) return;
            materializing = true;
            try
            {
                // Bypass Load's cache, which holds the placeholder. The source is
                // temporary and must not join ContentManager's disposal list.
                using var source = fontPage
                    ? ReadFontPage(content, asset, payloadOffset)
                    : (T)ReadAsset.Invoke(content, [asset, (Action<IDisposable>)(_ => { })])!;
                Adopt.Invoke(target, [source]);
                foreach (var property in new[] { "Format", "LevelCount" })
                {
                    var info = Texture.GetProperty(property, Flags)!;
                    info.SetValue(target, info.GetValue(source));
                }
            }
            finally { materializing = false; }
        };
        target = (T)Create.Invoke([device, width, height, upload]);
        return target;
    }
    private static T ReadFontPage(object content, string asset, long offset)
    {
        using var stream = (Stream)OpenStream.Invoke(content, [asset])!;
        var header = new byte[4];
        stream.ReadExactly(header);
        using var xnb = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        object?[] args = [asset, stream, xnb, (char)header[3], null];
        using var decoded = (BinaryReader)DecodeXnb.Invoke(content, args)!;
        // Reopen just this embedded page, rather than loading every font page.
        decoded.BaseStream.Position = offset;
        return (T)ReadTexture.Invoke(Activator.CreateInstance(TextureReader, nonPublic: true), [decoded, null])!;
    }

}
