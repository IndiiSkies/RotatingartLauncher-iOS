using LegacyTextureStreaming;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

internal static partial class DesktopPatches
{
    public static void PrepareLegacyMemory(string source, string output)
    {
        if (File.Exists(output)) throw new IOException("Use a new output file.");
        using var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(source))!);
        using var fna = AssemblyDefinition.ReadAssembly(source, new ReaderParameters { AssemblyResolver = resolver });
        PatchVanillaTextures(fna.MainModule);
        fna.Write(output);
    }

    private static void PatchVanillaTextures(ModuleDefinition module)
    {
        var texture = module.GetType("Microsoft.Xna.Framework.Graphics.Texture2D");
        if (!texture.Methods.Any(m => m.IsConstructor && m.Parameters.Count == 4 && m.Parameters[3].ParameterType.FullName == "System.Action"))
            throw new InvalidDataException("Requires matching deferred-texture FNA");
        var read = module.GetType("Microsoft.Xna.Framework.Content.Texture2DReader").Methods.Single(m => m.Name == "Read" && !m.IsConstructor);
        if (read.Body.Instructions.Any(i => i.Operand is MethodReference m && m.Name == "TryRead"))
            throw new InvalidDataException("Vanilla streaming already applied");
        var owner = new GenericInstanceType(module.ImportReference(typeof(VanillaTextures<>)));
        owner.GenericArguments.Add(texture);
        var imported = module.ImportReference(typeof(VanillaTextures<>).GetMethod("TryRead")!);
        var helper = new MethodReference(imported.Name, imported.ReturnType, owner);
        foreach (var parameter in imported.Parameters) helper.Parameters.Add(new ParameterDefinition(parameter.ParameterType));
        read.Body.SimplifyMacros();
        var il = read.Body.GetILProcessor(); var first = read.Body.Instructions[0];
        var fallback = Instruction.Create(OpCodes.Pop);
        foreach (var instruction in new[] {
            Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Ldarg_2),
            Instruction.Create(OpCodes.Call, helper), Instruction.Create(OpCodes.Dup),
            Instruction.Create(OpCodes.Brfalse, fallback), Instruction.Create(OpCodes.Ret), fallback })
            il.InsertBefore(first, instruction);
        read.Body.OptimizeMacros();
    }
}
