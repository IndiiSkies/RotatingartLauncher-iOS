using System.Reflection;
using System.Runtime.Loader;

namespace LegacyTextureStreaming;

public static class LegacyModAssemblyLoader
{
    public static Assembly Load(byte[] image, byte[]? symbols, Type gameJsonType)
    {
        // Keep the same per-assembly isolation as Assembly.Load(byte[], byte[]).
        // Resolve JSON before Mono can fall back to the launcher’s copy.
        var context = new ModLoadContext(gameJsonType.Assembly);
        using var assemblyStream = new MemoryStream(image, writable: false);
        using var symbolStream = symbols is null ? null : new MemoryStream(symbols, writable: false);
        return context.LoadFromStream(assemblyStream, symbolStream);
    }

    private sealed class ModLoadContext(Assembly gameJson) : AssemblyLoadContext
    {
        protected override Assembly? Load(AssemblyName name) =>
            name.Name == "Newtonsoft.Json" ? gameJson : null;
    }
}
