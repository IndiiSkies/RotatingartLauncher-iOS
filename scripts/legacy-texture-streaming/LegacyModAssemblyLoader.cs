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

    public static bool ApplyFargoLoadOrder(Array mods, object? mod)
    {
        if (mod?.GetType().GetField("UseIOSLoadOrder", BindingFlags.Static | BindingFlags.NonPublic) is null)
            return false;
        var index = Array.IndexOf(mods, mod);
        if (index < 0)
            return false;
        Array.Copy(mods, index + 1, mods, index, mods.Length - index - 1);
        mods.SetValue(mod, mods.Length - 1);
        return true;
    }

    private sealed class ModLoadContext(Assembly gameJson) : AssemblyLoadContext
    {
        protected override Assembly? Load(AssemblyName name) =>
            name.Name == "Newtonsoft.Json" ? gameJson : null;
    }
}
