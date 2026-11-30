using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

internal static partial class DesktopPatches
{
    public static void PrepareLegacyTileBuffers(string source, string fnaPath, string output)
    {
        if (File.Exists(output)) throw new IOException("Use a new output file.");
        using var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(source))!);
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(fnaPath))!);
        using var game = AssemblyDefinition.ReadAssembly(source, new ReaderParameters { AssemblyResolver = resolver });
        PatchLegacyTileBuffers(game.MainModule, fnaPath);
        Write(game, output);
    }

    private static void PatchLegacyTileBuffers(ModuleDefinition module, string fnaPath)
    {
        using var fna = AssemblyDefinition.ReadAssembly(fnaPath);
        var tile = module.GetType("Terraria.Graphics.TileBatch");
        var patched = 0;
        foreach (var name in new[] { "DrawBatch", "SortedDrawBatch", "SortAndApplyIndexData" })
        {
            var method = tile.Methods.Single(m => m.Name == name);
            method.Body.SimplifyMacros();
            foreach (var call in method.Body.Instructions.Where(i => i.Operand is GenericInstanceMethod m &&
                         m.Name == "SetData" && m.Parameters.Count == 3).ToArray())
            {
                var original = (GenericInstanceMethod)call.Operand;
                if (original.DeclaringType.Name is not ("VertexBuffer" or "IndexBuffer" or "DynamicIndexBuffer"))
                    throw new InvalidDataException("Unexpected tile upload receiver.");
                var vertex = original.DeclaringType.Name == "VertexBuffer";
                var dynamicType = fna.MainModule.GetType("Microsoft.Xna.Framework.Graphics." +
                    (vertex ? "DynamicVertexBuffer" : "DynamicIndexBuffer"));
                var upload = new GenericInstanceMethod(module.ImportReference(dynamicType.Methods.Single(m =>
                    m.Name == "SetData" && m.Parameters.Count == 4)));
                foreach (var arg in original.GenericArguments) upload.GenericArguments.Add(module.ImportReference(arg));
                var helper = new MethodDefinition("UploadTileBatch" + patched,
                    MethodAttributes.Private | MethodAttributes.Static, module.TypeSystem.Void);
                helper.Parameters.Add(new ParameterDefinition(module.ImportReference(original.DeclaringType)));
                helper.Parameters.Add(new ParameterDefinition(new ArrayType(module.ImportReference(original.GenericArguments.Single()))));
                helper.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));
                helper.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));
                tile.Methods.Add(helper);
                // Discard even a short final batch so queued GPU draws retain
                // the previous contents. SpriteBatch owns a dynamic buffer.
                Rewrite(helper, Instruction.Create(OpCodes.Ldarg_0),
                    Instruction.Create(OpCodes.Castclass, module.ImportReference(dynamicType)),
                    Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Ldarg_2),
                    Instruction.Create(OpCodes.Ldarg_3), Instruction.Create(OpCodes.Ldc_I4_1),
                    Instruction.Create(OpCodes.Callvirt, upload), Instruction.Create(OpCodes.Ret));
                call.OpCode = OpCodes.Call;
                call.Operand = helper;
                patched++;
            }
            method.Body.OptimizeMacros();
        }
        if (patched != 3) throw new InvalidDataException($"Expected three Legacy tile buffer uploads, found {patched}.");
    }
}
