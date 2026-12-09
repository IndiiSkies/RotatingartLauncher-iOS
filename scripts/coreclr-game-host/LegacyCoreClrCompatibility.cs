using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace RotatingArtLauncher;

internal static unsafe class LegacyCoreClrCompatibility
{
    [DllImport("__Internal", EntryPoint = "RAL_CoreClrPatchData")]
    private static extern int PatchData(byte* destination, byte* expected, byte* replacement, nuint length);

    internal static bool RepairMarbleSlabHook(Assembly assembly, string path)
    {
        var method = MarbleSlabMethod(assembly);
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        var definition = pe.GetMetadataReader().GetMethodDefinition(
            (MethodDefinitionHandle)MetadataTokens.Handle(method.MetadataToken));
        var original = pe.GetMethodBody(definition.RelativeVirtualAddress).GetILBytes()!;
        // The hook erases the private Slab struct to System.ValueType. Its
        // wrapper must box Slab before Invoke, even when no hook is installed:
        // CoreCLR validates both branches while compiling the wrapper.
        if (original.Length != 0x41 || original[0x0d] != 0x74 || original[0x12] != 0x02 ||
            original[0x13] != 0xfe || original[0x14] != 0x09 ||
            original[0x15] != 1 || original[0x16] != 0 || original[0x23] != 0x6f)
            throw new NotSupportedException("The Legacy marble hook is not the pinned preparation layout.");
        var replacement = (byte[])original.Clone();
        replacement.AsSpan(0x0d, 10).Clear();
        replacement[0x0d] = 0x02; // ldarg.0 (this)
        replacement[0x0e] = 0x03; // ldarg.1 (Slab)
        replacement[0x0f] = 0x8c; // box Slab
        BitConverter.TryWriteBytes(replacement.AsSpan(0x10, 4), method.GetParameters()[0].ParameterType.MetadataToken);
        return PatchMethod(assembly, pe, definition, original, replacement);
    }

    internal static bool RepairActiveSoundHook(Assembly assembly, string path)
    {
        var method = assembly.GetType("Terraria.Main", true)!.GetMethod("GetActiveSound",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();
        var definition = reader.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.Handle(method.MetadataToken));
        var original = pe.GetMethodBody(definition.RelativeVirtualAddress).GetILBytes()!;
        if (original.Length != 39 || original[13] != 0x74 || original[18] != 0xfe ||
            original[19] != 0x09 || original[20] != 0 || original[21] != 0 || original[22] != 0x6f)
            throw new NotSupportedException("The Legacy sound hook is not the pinned preparation layout.");
        var slotId = reader.TypeReferences.Single(handle =>
        {
            var type = reader.GetTypeReference(handle);
            return reader.GetString(type.Namespace) == "ReLogic.Utilities" && reader.GetString(type.Name) == "SlotId";
        });
        // The prepared hook delegate takes object, but its wrapper passes a
        // SlotId value without boxing. Reuse the redundant delegate cast and
        // long argument load's space. The hook and original fallback stay live.
        var replacement = (byte[])original.Clone();
        replacement.AsSpan(13, 9).Clear();
        replacement[13] = 0x02; // ldarg.0
        replacement[14] = 0x8c; // box
        BitConverter.TryWriteBytes(replacement.AsSpan(15, 4), MetadataTokens.GetToken(slotId));
        return PatchMethod(assembly, pe, definition, original, replacement);
    }

    internal static bool RepairArchiveCache(Assembly assembly, string path)
    {
        var method = CacheMethod(assembly);
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        var definition = pe.GetMetadataReader().GetMethodDefinition(
            (MethodDefinitionHandle)MetadataTokens.Handle(method.MetadataToken));
        var body = pe.GetMethodBody(definition.RelativeVirtualAddress);
        var original = body.GetILBytes()!;
        // The pinned preparation leaves FileEntry on the stack when either
        // extension filter branches to the skip block. Mono tolerates that
        // merge; CoreCLR correctly rejects it. Move the store's receiver load
        // after the filters, keeping the same filtering and streaming behavior.
        if (original.Length != 0xc8 || original[0x6f] != 0x08 || original[0x70] != 0x08 ||
            original[0x85] != 0x3a || original[0x9f] != 0x3a || original[0xa4] != 0x02 ||
            BitConverter.ToInt32(original, 0x86) != -52 || BitConverter.ToInt32(original, 0xa0) != -78)
            throw new NotSupportedException("The Legacy archive cache is not the pinned preparation layout.");
        var replacement = (byte[])original.Clone();
        original.AsSpan(0x70, 0x34).CopyTo(replacement.AsSpan(0x6f));
        replacement[0xa3] = 0x08;
        BitConverter.TryWriteBytes(replacement.AsSpan(0x85, 4), -51);
        BitConverter.TryWriteBytes(replacement.AsSpan(0x9f, 4), -77);

        return PatchMethod(assembly, pe, definition, original, replacement);
    }

    private static bool PatchMethod(Assembly assembly, PEReader pe, MethodDefinition definition,
        byte[] original, byte[] replacement)
    {
        if (pe.PEHeaders.SectionHeaders.Any(section =>
            (section.SectionCharacteristics & SectionCharacteristics.MemWrite) != 0) ||
            !assembly.TryGetRawMetadata(out var metadata, out _))
            throw new NotSupportedException("The Legacy repair requires the pinned flat IL image.");
        var metadataOffset = FileOffset(pe.PEHeaders, pe.PEHeaders.CorHeader!.MetadataDirectory.RelativeVirtualAddress);
        var image = metadata - metadataOffset;
        var header = pe.GetEntireImage().GetContent(0, 64);
        if (!new ReadOnlySpan<byte>(image, 64).SequenceEqual(header.AsSpan()))
            throw new BadImageFormatException("The loaded Legacy metadata does not match its flat image.");
        var offset = FileOffset(pe.PEHeaders, definition.RelativeVirtualAddress);
        var methodHeader = image + offset;
        var headerSize = (methodHeader[0] & 3) == 2 ? 1 :
            ((methodHeader[0] | methodHeader[1] << 8) >> 12) * 4;
        var il = methodHeader + headerSize;
        if (new ReadOnlySpan<byte>(il, replacement.Length).SequenceEqual(replacement)) return false;
        if (!new ReadOnlySpan<byte>(il, original.Length).SequenceEqual(original))
            throw new BadImageFormatException("The loaded Legacy method does not match the pinned IL.");
        fixed (byte* before = original, after = replacement)
        {
            var status = PatchData(il, before, after, (nuint)original.Length);
            if (status != 0) throw new InvalidOperationException($"The Legacy in-memory repair failed ({status}).");
        }
        GC.KeepAlive(assembly);
        return true;
    }

    internal static int SmokeTest(string path)
    {
        CoreClrGameHost.InitializeInterop();
        var context = new GameLoadContext(Path.GetDirectoryName(path)!, false, null, true);
        AppDomain.CurrentDomain.AssemblyResolve += context.ResolveEmbeddedDependency;
        try
        {
            var assembly = context.LoadFromAssemblyPath(path);
            RepairArchiveCache(assembly, path);
            RepairActiveSoundHook(assembly, path);
            RepairMarbleSlabHook(assembly, path);
            RuntimeHelpers.PrepareMethod(MarbleSlabMethod(assembly).MethodHandle);
            RuntimeHelpers.PrepareMethod(assembly.GetType("Terraria.Main", true)!.GetMethod("GetActiveSound",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.MethodHandle);
            var method = CacheMethod(assembly);
            var instance = RuntimeHelpers.GetUninitializedObject(method.DeclaringType!);
            try { method.Invoke(instance, [null]); }
            catch (TargetInvocationException error) when (error.InnerException is NullReferenceException)
            {
                // Reaching the null instance fields proves the real pinned
                // method compiled. No archive or save data is opened or changed.
                return 42;
            }
            return -48;
        }
        finally { AppDomain.CurrentDomain.AssemblyResolve -= context.ResolveEmbeddedDependency; }
    }

    private static MethodInfo CacheMethod(Assembly assembly) =>
        assembly.GetType("Terraria.ModLoader.Core.TmodFile", true)!.GetMethod("CacheFiles",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

    private static MethodInfo MarbleSlabMethod(Assembly assembly) =>
        assembly.GetType("Terraria.GameContent.Biomes.MarbleBiome", true)!.GetMethod("PlaceSlab",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

    private static int FileOffset(PEHeaders headers, int rva)
    {
        foreach (var section in headers.SectionHeaders)
            if (rva >= section.VirtualAddress && rva - section.VirtualAddress < section.VirtualSize)
                return checked(section.PointerToRawData + rva - section.VirtualAddress);
        throw new BadImageFormatException("The Legacy method RVA is outside its image.");
    }
}
