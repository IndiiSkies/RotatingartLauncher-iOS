using Mono.Cecil;
using Mono.Cecil.Cil;

internal static partial class DesktopPatches
{
    private static void PatchLegacyFnaDeferredTextures(ModuleDefinition module)
    {
        const string graphics = "Microsoft.Xna.Framework.Graphics.";
        var texture = module.GetType(graphics + "Texture");
        var texture2D = module.GetType(graphics + "Texture2D");
        var resource = module.GetType(graphics + "GraphicsResource");
        var device = module.GetType(graphics + "GraphicsDevice");
        var handle = texture.Fields.Single(field => field.Name == "texture");
        MethodDefinition Get(TypeDefinition type, string name) => type.Methods.Single(method => method.Name == name);

        var initializer = new FieldDefinition("deferredUpload", FieldAttributes.Assembly, module.ImportReference(typeof(Action)));
        texture.Fields.Add(initializer);
        var getHandle = new MethodDefinition("GetTextureHandle", MethodAttributes.Assembly, handle.FieldType);
        texture.Methods.Add(getHandle);
        var readHandle = Instruction.Create(OpCodes.Ldarg_0);
        var invoke = Instruction.Create(OpCodes.Callvirt, module.ImportReference(typeof(Action).GetMethod(nameof(Action.Invoke))!));
        Rewrite(getHandle, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, initializer),
            Instruction.Create(OpCodes.Dup), Instruction.Create(OpCodes.Brtrue_S, invoke),
            Instruction.Create(OpCodes.Pop), Instruction.Create(OpCodes.Br_S, readHandle),
            invoke, readHandle, Instruction.Create(OpCodes.Ldfld, handle), Instruction.Create(OpCodes.Ret));

        // Only pixel reads, uploads and bindings should materialize a texture.
        var setName = Get(texture, "set_Name");
        foreach (var method in module.GetTypes().SelectMany(type => type.Methods).Where(method =>
                     method.HasBody && method != getHandle && method != setName))
        foreach (var read in method.Body.Instructions.Where(instruction =>
                     instruction.OpCode == OpCodes.Ldfld && instruction.Operand == handle))
        {
            read.OpCode = OpCodes.Call;
            read.Operand = getHandle;
        }

        // Setting a debug label is metadata-only while the texture is deferred.
        var labelEnd = setName.Body.Instructions.Last();
        var labelStart = (Instruction)setName.Body.Instructions.First(instruction =>
            instruction.OpCode == OpCodes.Brtrue_S).Operand;
        var labelIL = setName.Body.GetILProcessor();
        var labelDevice = labelStart.Next;
        foreach (var instruction in new[]
        {
            Instruction.Create(OpCodes.Ldfld, initializer), Instruction.Create(OpCodes.Brtrue_S, labelEnd),
            Instruction.Create(OpCodes.Ldarg_0)
        })
            labelIL.InsertBefore(labelDevice, instruction);

        // Move the fully uploaded handle without changing the texture object held by mods.
        var adopt = new MethodDefinition("AdoptDeferredTexture", MethodAttributes.Public, module.TypeSystem.Void);
        adopt.Parameters.Add(new ParameterDefinition(texture));
        texture.Methods.Add(adopt);
        Rewrite(adopt, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1),
            Instruction.Create(OpCodes.Ldfld, handle), Instruction.Create(OpCodes.Stfld, handle),
            Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Ldc_I4_0),
            Instruction.Create(OpCodes.Conv_I), Instruction.Create(OpCodes.Stfld, handle),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldnull),
            Instruction.Create(OpCodes.Stfld, initializer), Instruction.Create(OpCodes.Ret));

        var dispose = Get(texture, "Dispose");
        var disposeIL = dispose.Body.GetILProcessor();
        var entry = dispose.Body.Instructions[0];
        disposeIL.InsertBefore(entry, Instruction.Create(OpCodes.Ldarg_0));
        disposeIL.InsertBefore(entry, Instruction.Create(OpCodes.Ldnull));
        disposeIL.InsertBefore(entry, Instruction.Create(OpCodes.Stfld, initializer));

        var ctor = new MethodDefinition(".ctor", MethodAttributes.Public | MethodAttributes.SpecialName |
            MethodAttributes.RTSpecialName, module.TypeSystem.Void);
        foreach (var parameter in new[] { device, module.TypeSystem.Int32, module.TypeSystem.Int32, initializer.FieldType })
            ctor.Parameters.Add(new ParameterDefinition(parameter));
        texture2D.Methods.Add(ctor);
        Rewrite(ctor, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, Get(texture, ".ctor")),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1),
            Instruction.Create(OpCodes.Call, Get(resource, "set_GraphicsDevice")),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_2),
            Instruction.Create(OpCodes.Call, Get(texture2D, "set_Width")),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_3),
            Instruction.Create(OpCodes.Call, Get(texture2D, "set_Height")),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldc_I4_1),
            Instruction.Create(OpCodes.Call, Get(texture, "set_LevelCount")),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_S, ctor.Parameters[3]),
            Instruction.Create(OpCodes.Stfld, initializer), Instruction.Create(OpCodes.Ret));
    }
}
