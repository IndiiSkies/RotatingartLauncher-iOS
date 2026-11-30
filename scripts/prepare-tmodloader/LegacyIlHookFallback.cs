using Mono.Cecil;
using Mono.Cecil.Cil;

internal static partial class DesktopPatches
{
    public static void PrepareLegacyIlHookFallback(string source, string output)
    {
        if (File.Exists(output)) throw new IOException("Use a new output file.");
        using var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(source))!);
        using var assembly = AssemblyDefinition.ReadAssembly(source, new ReaderParameters { AssemblyResolver = resolver });
        SkipLegacyIlHooks(assembly.MainModule);
        Write(assembly, output);
    }

    private static void SkipLegacyIlHooks(ModuleDefinition module)
    {
        var endpoints = module.GetType("MonoMod.RuntimeDetour.HookGen.HookEndpointManager")
            ?? throw new InvalidDataException("Missing Legacy HookEndpointManager.");
        var modify = endpoints.Methods.Where(m => m.Name == "Modify").ToArray();
        var unmodify = endpoints.Methods.Where(m => m.Name == "Unmodify").ToArray();
        if (modify.Length != 2 || unmodify.Length != 2 ||
            modify.Concat(unmodify).Any(m => !m.IsStatic || m.ReturnType.FullName != "System.Void" ||
                m.Parameters.Count != 2 || m.Parameters[0].ParameterType.FullName != "System.Reflection.MethodBase" ||
                m.Parameters[1].ParameterType.FullName != "System.Delegate"))
            throw new InvalidDataException("Unexpected Legacy IL hook API.");
        var errorWriter = module.ImportReference(typeof(Console).GetProperty(nameof(Console.Error))!.GetMethod!);
        var warn = module.ImportReference(typeof(TextWriter).GetMethod(nameof(TextWriter.WriteLine),
            [typeof(string), typeof(object)])!);
        // Patch both overloads directly: do not depend on a particular version's
        // generic forwarding implementation, and do not construct an ILHook.
        foreach (var method in modify)
            Rewrite(method, Instruction.Create(OpCodes.Call, errorWriter),
                Instruction.Create(OpCodes.Ldstr, "RAL: skipped unsupported Legacy IL hook for {0}; original method unchanged."),
                Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Callvirt, warn), Instruction.Create(OpCodes.Ret));
        // Nothing was registered. Removal, including repeated or unmatched
        // removal during failed mod initialization, must be harmless too.
        foreach (var method in unmodify) Rewrite(method, Instruction.Create(OpCodes.Ret));
    }
}
