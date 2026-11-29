using LegacyTextureStreaming;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

internal static partial class DesktopPatches
{
    public static void PrepareLegacyDisplay(string source, string output)
    {
        if (File.Exists(output)) throw new IOException("Use a new output file.");
        using var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(source))!);
        using var game = AssemblyDefinition.ReadAssembly(source, new ReaderParameters { AssemblyResolver = resolver });
        PatchLegacyDisplay(game.MainModule);
        game.Write(output);
    }

    private static void PatchLegacyDisplay(ModuleDefinition module)
    {
        var entry = module.EntryPoint ?? throw new InvalidDataException("Missing game entry point");
        var hasOrientation = entry.Body.Instructions.Any(i => i.Operand is MethodReference m &&
            m.DeclaringType.FullName == typeof(LegacyDisplay).FullName && m.Name == nameof(LegacyDisplay.PrepareOrientation));
        if (!hasOrientation)
        {
            entry.Body.GetILProcessor().InsertBefore(entry.Body.Instructions[0], Instruction.Create(OpCodes.Call,
                module.ImportReference(typeof(LegacyDisplay).GetMethod(nameof(LegacyDisplay.PrepareOrientation))!)));
        }
        var main = module.GetType("Terraria.Main") ?? throw new InvalidDataException("Missing Terraria.Main");
        var draw = main.Methods.Single(m => m.Name == "<RALOriginal>DrawMenu" ||
            (m.Name == "DrawMenu" && !main.Methods.Any(x => x.Name == "<RALOriginal>DrawMenu")));
        if (draw.Body.Instructions.Any(i => i.Operand is MethodReference m && m.DeclaringType.FullName == typeof(LegacyDisplay).FullName))
        {
            if (hasOrientation) throw new InvalidDataException("Legacy display compatibility is already applied.");
            return;
        }
        draw.Body.SimplifyMacros();
        var il = draw.Body.GetILProcessor();
        var first = draw.Body.Instructions[0];
        il.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_0));
        il.InsertBefore(first, Instruction.Create(OpCodes.Call, module.ImportReference(typeof(LegacyDisplay).GetMethod(nameof(LegacyDisplay.Update))!)));
        draw.Body.OptimizeMacros();
    }
}
