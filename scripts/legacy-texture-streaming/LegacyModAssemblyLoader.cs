using System.Reflection;
using System.Runtime.Loader;

namespace LegacyTextureStreaming;

public static class LegacyModAssemblyLoader
{
    public static Assembly Load(byte[] image, byte[]? symbols, Type gameJsonType)
    {
        // Keep mod images isolated, but bind their dependencies to the running
        // game's context before the runtime can fall back to Default. Otherwise
        // Terraria.ModLoader.Mod can come from another copy of Terraria, making
        // IsSubclassOf return false even though the mod has a valid entry class.
        var gameJson = gameJsonType.Assembly;
        var owner = AssemblyLoadContext.GetLoadContext(gameJson) ?? AssemblyLoadContext.Default;
        var context = new ModLoadContext(gameJson, owner);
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

    private sealed class ModLoadContext(Assembly gameJson, AssemblyLoadContext owner) : AssemblyLoadContext
    {
        protected override Assembly? Load(AssemblyName name)
        {
            if (name.Name == "Newtonsoft.Json")
                return gameJson;
            // Return already-loaded game types directly. In particular, never
            // let the host's Terraria/FNA satisfy references to this game.
            foreach (var assembly in owner.Assemblies)
                if (string.Equals(assembly.GetName().Name, name.Name, StringComparison.OrdinalIgnoreCase))
                    return assembly;
            try
            {
                return owner.LoadFromAssemblyName(name);
            }
            catch (FileNotFoundException)
            {
                // Leave unknown mod/library names to tModLoader's existing
                // AssemblyResolve table. Do not hide corrupt/incompatible DLLs.
                return null;
            }
        }
    }
}
