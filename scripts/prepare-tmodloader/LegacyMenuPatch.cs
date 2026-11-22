using LegacyTextureStreaming;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

internal static partial class DesktopPatches
{
    public static void PrepareLegacyMenu(string source, string output)
    {
        if (File.Exists(output)) throw new IOException("Use a new output file.");
        using var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(source))!);
        using var game = AssemblyDefinition.ReadAssembly(source, new ReaderParameters { AssemblyResolver = resolver });
        if (game.Name.Name != "Terraria" || game.Name.Version != new Version(1, 3, 5, 3))
            throw new InvalidDataException("Expected the prepared Legacy Terraria 1.3.5.3 assembly.");
        PatchLegacyMenuPresentation(game.MainModule);
        game.Write(output);
    }

    private static void PatchLegacyMenuPresentation(ModuleDefinition module)
    {
        var main = module.GetType("Terraria.Main");
        var audio = main.Methods.Single(m => m.Name == "UpdateAudio");
        if (audio.Body.Instructions.Any(i => i.Operand is MethodReference m && m.DeclaringType.FullName == typeof(LegacyMenuPresentation).FullName))
            throw new InvalidDataException("Legacy menu compatibility is already applied.");
        audio.Body.SimplifyMacros();
        // Match the same first newMusic read as the original music mod's IL edit.
        var read = audio.Body.Instructions.First(i => i.OpCode == OpCodes.Ldfld && i.Operand is FieldReference f && f.Name == "newMusic");
        var il = audio.Body.GetILProcessor();
        var instance = Instruction.Create(OpCodes.Ldarg_0);
        il.InsertAfter(read, instance);
        il.InsertAfter(instance, Instruction.Create(OpCodes.Call, module.ImportReference(typeof(LegacyMenuPresentation).GetMethod(nameof(LegacyMenuPresentation.SelectMusic))!)));
        var draw = main.Methods.Single(m => m.Name == "DrawMenu");
        draw.Body.SimplifyMacros();
        var firstLogo = draw.Body.Instructions.First(i => i.OpCode == OpCodes.Ldsfld && i.Operand is FieldReference f && f.Name == "logoTexture");
        var batch = firstLogo.Previous;
        if (batch.OpCode != OpCodes.Ldsfld || batch.Operand is not FieldReference field || field.Name != "spriteBatch")
            throw new InvalidDataException("Unexpected Legacy logo drawing sequence.");
        var graphics = draw.Body.GetILProcessor();
        graphics.InsertBefore(batch, Instruction.Create(OpCodes.Ldarg_0));
        graphics.InsertBefore(batch, Instruction.Create(OpCodes.Call, module.ImportReference(typeof(LegacyMenuPresentation).GetMethod(nameof(LegacyMenuPresentation.DrawBackground))!)));
        audio.Body.OptimizeMacros();
        draw.Body.OptimizeMacros();
    }
}
