using Mono.Cecil;
using Mono.Cecil.Cil;

internal static partial class DesktopPatches
{
    public static void PrepareLegacyZipRead(string source, string output)
    {
        if (File.Exists(output)) throw new IOException("Use a new output file.");
        using var zip = AssemblyDefinition.ReadAssembly(source);
        PatchLegacyZipRead(zip.MainModule);
        Write(zip, output);
    }

    private static void PatchLegacyZipRead(ModuleDefinition module)
    {
        var method = module.GetType("Ionic.Zip.SharedUtilities").Methods.Single(m => m.Name == "ReadWithRetry");
        if (!method.IsStatic || method.Parameters.Count != 5 || method.ReturnType.FullName != "System.Int32")
            throw new InvalidDataException("Unexpected Legacy ZIP read API.");
        // Its Windows-lock retry catch references SecurityPermission from
        // mscorlib 2.0. Mono resolves that missing type before any read, even
        // when no IOException occurs. iOS has no Windows lock-violation retry;
        // use the normal Stream API and propagate genuine read failures.
        Rewrite(method, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1),
            Instruction.Create(OpCodes.Ldarg_2), Instruction.Create(OpCodes.Ldarg_3),
            Instruction.Create(OpCodes.Callvirt, module.ImportReference(typeof(Stream).GetMethod(nameof(Stream.Read),
                [typeof(byte[]), typeof(int), typeof(int)])!)), Instruction.Create(OpCodes.Ret));
    }
}
