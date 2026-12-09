using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

namespace RotatingArtLauncher;

internal sealed class GameLoadContext(string directory, bool terrariaCompatibility, string? terrariaAotPath, bool tModLoader) : AssemblyLoadContext
{
    public Assembly? EmbeddedLibraryOwner { get; set; }

    public Assembly? ResolveBundledDependency(AssemblyLoadContext _, AssemblyName name) =>
        name.Name is { Length: > 0 } simpleName ? LoadGameAssembly(simpleName) : null;

    public IntPtr ResolveBundledNativeLibrary(Assembly _, string name) => LoadUnmanagedDll(name);

    protected override Assembly? Load(AssemblyName name)
    {
        if (name.Name is not { Length: > 0 } simpleName ||
            simpleName != Path.GetFileName(simpleName) || simpleName is "." or "..")
            return null;

        if (terrariaCompatibility && simpleName == "Newtonsoft.Json")
            return typeof(Newtonsoft.Json.JsonConvert).Assembly;

        // Keep framework types shared with the host and resolve game libraries locally.
        if (simpleName is "mscorlib" or "netstandard" or "System" ||
            simpleName.StartsWith("System.", StringComparison.Ordinal) ||
            simpleName.StartsWith("Microsoft.Win32.", StringComparison.Ordinal))
        {
            try
            {
                return Default.LoadFromAssemblyName(name);
            }
            catch (FileNotFoundException)
            {
                // Some games carry framework-adjacent NuGet dependencies.
            }
        }

        return LoadGameAssembly(simpleName);
    }

    // Desktop titles sometimes load embedded dependencies with Assembly.Load(byte[]).
    // Mono gives those assemblies an isolated context, which still needs the game's libraries.
    public Assembly? ResolveEmbeddedDependency(object? sender, ResolveEventArgs args)
    {
        var simpleName = new AssemblyName(args.Name).Name;
        // FNA resolves XNB reader types by assembly name, including on worker threads.
        if (simpleName == "FNA" || ((terrariaCompatibility || tModLoader) && simpleName == "ReLogic"))
            return LoadGameAssembly(simpleName);

        // A mod's collectible context can request tModLoader's own libraries.
        // Mono sometimes reports CoreLib as the requester during metadata inspection.
        if (tModLoader && simpleName is not null)
            return LoadGameAssembly(simpleName);

        if (args.RequestingAssembly is not { Location.Length: 0 } requesting ||
            GetLoadContext(requesting) == Default)
            return null;

        return simpleName is null ? null : LoadGameAssembly(simpleName);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The project copies the .NET libraries for external games.")]
    private Assembly? LoadGameAssembly(string simpleName)
    {
        if (simpleName != Path.GetFileName(simpleName) || simpleName is "." or "..")
            return null;
        var loaded = Assemblies.FirstOrDefault(assembly => assembly.GetName().Name == simpleName);
        if (loaded is not null)
            return loaded;

        if (terrariaAotPath is not null)
        {
            var bundled = Path.Combine(Path.GetDirectoryName(terrariaAotPath)!, simpleName + ".dll");
            if (File.Exists(bundled))
                return Default.LoadFromAssemblyPath(bundled);
        }

        var path = Path.Combine(directory, simpleName + ".dll");
        if (File.Exists(path))
        {
#if RAL_CORECLR_HOST
            // The frozen OSX Steamworks binding is pure IL in an AMD64 PE32+
            // container. Mono tolerates that header on ARM64; CoreCLR checks it.
            // Adapt only this unsigned IL image in memory, preserving the archive.
            if (simpleName == "Steamworks.NET")
                return LoadLegacySteamworks(path);
#endif
            return LoadFromAssemblyPath(path);
        }

        if (tModLoader)
            return FindTModLoaderDependency(simpleName);

        // Terraria's desktop resolver uses Assembly.Load(byte[]), which isolates
        // dependencies. Load its embedded libraries in the game context instead.
        if (EmbeddedLibraryOwner is not { } owner)
            return null;

        var resource = owner.GetManifestResourceNames().FirstOrDefault(name =>
            name.StartsWith("Terraria.Libraries.", StringComparison.Ordinal) &&
            name.EndsWith("." + simpleName + ".dll", StringComparison.OrdinalIgnoreCase));
        if (resource is null)
            return null;
        using var embedded = owner.GetManifestResourceStream(resource);
        return embedded is null ? null : LoadFromStream(embedded);
    }

#if RAL_CORECLR_HOST
    private Assembly LoadLegacySteamworks(string path)
    {
        var image = File.ReadAllBytes(path);
        using var original = new MemoryStream(image, writable: false);
        using var pe = new System.Reflection.PortableExecutable.PEReader(original);
        var headers = pe.PEHeaders;
        var clr = headers.CorHeader;
        if (headers.CoffHeader.Machine != System.Reflection.PortableExecutable.Machine.Amd64 ||
            headers.PEHeader?.Magic != System.Reflection.PortableExecutable.PEMagic.PE32Plus ||
            clr is null || clr.Flags != System.Reflection.PortableExecutable.CorFlags.ILOnly ||
            clr.ManagedNativeHeaderDirectory.Size != 0 || clr.StrongNameSignatureDirectory.Size != 0)
            throw new BadImageFormatException("The Legacy Steamworks binding is not the expected unsigned IL-only image.");
        var offset = BitConverter.ToInt32(image, 0x3c) + 4;
        image[offset] = 0x64;
        image[offset + 1] = 0xaa; // ARM64 PE32+; the managed IL is unchanged.
        using var adapted = new MemoryStream(image, writable: false);
        return LoadFromStream(adapted);
    }
#endif

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "tModLoader dependencies are imported at runtime.")]
    private Assembly? FindTModLoaderDependency(string simpleName)
    {
        var libraries = Path.Combine(directory, "Libraries");
        if (!Directory.Exists(libraries))
            return null;

        var matches = Directory.EnumerateFiles(libraries, simpleName + ".dll", SearchOption.AllDirectories)
            .Where(path => !Path.GetRelativePath(libraries, path).Split(Path.DirectorySeparatorChar)
                .Any(part => part is "Native" or "runtimes" or "BuildHost-netcore" or "BuildHost-net472"))
            .ToArray();
        return matches.Length switch
        {
            0 => null,
            1 => LoadFromAssemblyPath(matches[0]),
            _ => throw new InvalidOperationException($"Multiple copies of tModLoader dependency {simpleName}.")
        };
    }

    protected override IntPtr LoadUnmanagedDll(string name)
    {
        return name switch
        {
            "__Internal" or "SDL3" or "FNA3D" or "FAudio" or "theorafile" or "libtheorafile" => NativeLibrary.GetMainProgramHandle(),
            _ => IntPtr.Zero
        };
    }
}
