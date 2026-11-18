using LegacyTextureStreaming;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static partial class DesktopPatches
{
    public static void PrepareLegacyFargo(string source, string output) =>
        LegacyModArchive.Rewrite(source, output,
            "6FEDA442A55EAB8FFC636921847FCD63A3577743EED94DB115E178473C98882E", "Fargowiltas.FNA.dll", module =>
            {
                var mod = module.GetType("Fargowiltas.Fargowiltas");
                var hook = mod.Methods.Single(method => method.Name == "HookIntoLoad");
                Rewrite(hook, Instruction.Create(OpCodes.Ret));
                mod.Fields.Add(new FieldDefinition("UseIOSLoadOrder",
                    FieldAttributes.Private | FieldAttributes.Static | FieldAttributes.Literal, module.TypeSystem.Boolean)
                {
                    Constant = true
                });
            });

    private static void PatchLegacyFargoLoading(ModuleDefinition module)
    {
        var loader = module.GetType("Terraria.ModLoader.ModLoader");
        var getMod = loader.Methods.Single(method => method.Name == "GetMod" && !method.HasGenericParameters &&
            method.Parameters.Count == 1 && method.Parameters[0].ParameterType.MetadataType == MetadataType.String);
        var getMods = loader.Methods.Single(method => method.Name == "get_Mods");
        var content = module.GetType("Terraria.ModLoader.ModContent");
        var load = content.Methods.Single(method => method.Name == "Load");
        var resize = load.Body.Instructions.Single(instruction =>
            instruction.Operand is MethodReference method && method.Name == "ResizeArrays");
        var moveLast = module.ImportReference(typeof(LegacyModAssemblyLoader)
            .GetMethod(nameof(LegacyModAssemblyLoader.ApplyFargoLoadOrder))!);
        var fargoLoaded = new VariableDefinition(module.TypeSystem.Boolean);
        load.Body.Variables.Add(fargoLoaded);
        var il = load.Body.GetILProcessor();
        var entry = load.Body.Instructions[0];
        foreach (var instruction in new[]
        {
            Instruction.Create(OpCodes.Call, getMods),
            Instruction.Create(OpCodes.Ldstr, "Fargowiltas"),
            Instruction.Create(OpCodes.Call, getMod),
            Instruction.Create(OpCodes.Call, moveLast),
            Instruction.Create(OpCodes.Stloc, fargoLoaded)
        })
            il.InsertBefore(entry, instruction);

        // Fargo registers caught-NPC items during Load and requests a second resize before setup.
        var next = resize.Next;
        il.InsertBefore(next, Instruction.Create(OpCodes.Ldloc, fargoLoaded));
        il.InsertBefore(next, Instruction.Create(OpCodes.Brfalse, next));
        il.InsertBefore(next, Instruction.Create(OpCodes.Ldc_I4_0));
        il.InsertBefore(next, Instruction.Create(OpCodes.Call, (MethodReference)resize.Operand));
    }
}
