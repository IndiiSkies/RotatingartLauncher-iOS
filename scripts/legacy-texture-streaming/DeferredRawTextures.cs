using System.Runtime.CompilerServices;

namespace LegacyTextureStreaming;

public static class DeferredRawTextures<T> where T : class, IDisposable
{
    private sealed record Pending(string Entry, object Device, Func<string, bool, Stream> Open,
        Func<Func<T>, Task<T>> Dispatch);

    private static readonly ConditionalWeakTable<IDictionary<string, T>, Dictionary<string, Pending>> Archives = new();

    public static bool ShouldDefer(string path, int size) =>
        size >= 256 * 1024 && path.EndsWith(".rawimg", StringComparison.OrdinalIgnoreCase) &&
        (path.StartsWith("ExtraTextures/", StringComparison.Ordinal) ||
         (path.StartsWith("NPCs/", StringComparison.Ordinal) &&
          path.Contains("Glow", StringComparison.OrdinalIgnoreCase)));

    public static void Register(IDictionary<string, T> textures, string entry, object device,
        Func<string, bool, Stream> open, Func<Func<T>, Task<T>> dispatch)
    {
        var key = Path.ChangeExtension(entry, null);
        lock (textures)
        {
            textures[key] = null!;
            Archives.GetOrCreateValue(textures)[key] = new Pending(entry, device, open, dispatch);
        }
    }

    public static bool TryGet(IDictionary<string, T> textures, string key, out T value)
    {
        Pending pending;
        Dictionary<string, Pending> entries;
        lock (textures)
        {
            if (!textures.TryGetValue(key, out value!))
                return false;
            if (value is not null || !Archives.TryGetValue(textures, out entries!) ||
                !entries.TryGetValue(key, out pending!))
                return true;
        }

        // Every deferred miss is serialized on the graphics thread. Release
        // the dictionary lock before dispatching so the game thread can proceed.
        value = pending.Dispatch(() =>
        {
            lock (textures)
            {
                if (textures[key] is { } loaded)
                    return loaded;
                var texture = RawTextureLoader.LoadOnGraphicsThread<T>(pending.Device, pending.Open(pending.Entry, true));
                textures[key] = texture;
                entries.Remove(key);
                return texture;
            }
        }).GetAwaiter().GetResult();
        return true;
    }

    public static void Clear(IDictionary<string, T> textures)
    {
        lock (textures)
            Archives.Remove(textures);
    }
}
