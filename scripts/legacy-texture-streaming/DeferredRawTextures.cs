using System.Reflection;

namespace LegacyTextureStreaming;

public static class DeferredRawTextures<T> where T : class, IDisposable
{
    // Legacy mods use their own folder conventions. Only the texture format and size matter.
    public static bool ShouldDefer(string path, int size) =>
        size >= 8 * 1024 && path.EndsWith(".rawimg", StringComparison.OrdinalIgnoreCase);

    public static void Register(IDictionary<string, T> textures, string entry, object device,
        Func<Stream> initialOpen, Func<string, bool, Stream> reopen, Func<Func<T>, Task<T>> dispatch)
    {
        Stream? initial = null;
        try
        {
            // LoadResources owns the entry stream returned by initialOpen.
            initial = initialOpen();
            if (Create is null || Adopt is null)
                throw new InvalidOperationException("The installed FNA.dll is missing Legacy deferred-texture support. Restore the matching prepared FNA library.");
            using var reader = new BinaryReader(initial, System.Text.Encoding.UTF8, leaveOpen: true);
            var (width, height) = RawTextureLoader.ReadHeader(reader);
    
            var key = Path.ChangeExtension(entry, null);
            T? texture = null;
            var uploaded = false;
            Action upload = () => dispatch(() =>
            {
                var target = texture!;
                if (!uploaded && !(bool)IsDisposed.GetValue(target)!)
                {
                    using var source = RawTextureLoader.LoadOnGraphicsThread<T>(device, reopen(entry, true));
                    Name.SetValue(source, Name.GetValue(target));
                    Adopt.Invoke(target, [source]);
                    uploaded = true;
                }
                return target;
            }).GetAwaiter().GetResult();
    
            texture = (T)Create.Invoke([device, width, height, upload]);
            Name.SetValue(texture, key);
            lock (textures)
                textures[key] = texture;
        }
        catch
        {
            // LoadResources skips its normal cleanup when registration throws.
            // Release the entry here so unloading can still close the mod archive.
            initial?.Dispose();
            throw;
        }

    }

    private static readonly Type Device = typeof(T).Assembly.GetType("Microsoft.Xna.Framework.Graphics.GraphicsDevice", true)!;
    private static readonly ConstructorInfo? Create =
        typeof(T).GetConstructor([Device, typeof(int), typeof(int), typeof(Action)]);
    private static readonly MethodInfo? Adopt = typeof(T).GetMethod("AdoptDeferredTexture");
    private static readonly PropertyInfo IsDisposed = typeof(T).GetProperty("IsDisposed")!;
    private static readonly PropertyInfo Name = typeof(T).GetProperty("Name")!;
}
