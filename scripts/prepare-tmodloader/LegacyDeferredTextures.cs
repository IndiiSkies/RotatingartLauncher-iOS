using LegacyTextureStreaming;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static partial class DesktopPatches
{
    private static void PatchLegacyDeferredTextures(ModuleDefinition module)
    {
        var mod = module.GetType("Terraria.ModLoader.Mod");
        MethodDefinition Get(string name) => mod.Methods.Single(method => method.Name == name);
        var textures = mod.Fields.Single(field => field.Name == "textures");
        var texture = ((GenericInstanceType)textures.FieldType).GenericArguments[1];
        var owner = new GenericInstanceType(module.ImportReference(typeof(DeferredRawTextures<>)));
        owner.GenericArguments.Add(texture);
        MethodReference Deferred(string name)
        {
            var reference = module.ImportReference(typeof(DeferredRawTextures<>).GetMethod(name)!);
            var method = new MethodReference(reference.Name, reference.ReturnType, owner);
            foreach (var parameter in reference.Parameters)
                method.Parameters.Add(new ParameterDefinition(parameter.ParameterType));
            return method;
        }

        var load = Get("LoadResource");
        var entry = load.Body.Instructions[0];
        var il = load.Body.GetILProcessor();
        var getDevice = Get("LoadTexture").Body.Instructions.Select(i => i.Operand).OfType<MethodReference>()
            .First(method => method.Name == "get_GraphicsDevice");
        var ordinaryTextureLoad = module.GetType("Terraria.ModLoader.IO.ImageIO").Methods
            .Single(method => method.Name == "RawToTexture2DAsync");
        var dispatch = (MethodReference)ordinaryTextureLoad.Body.Instructions.Single(i => i.OpCode == OpCodes.Ldftn).Operand;
        var createDispatch = (MethodReference)ordinaryTextureLoad.Body.Instructions.Single(i => i.OpCode == OpCodes.Newobj).Operand;
        var createOpen = module.ImportReference(typeof(Func<string, bool, Stream>)
            .GetConstructor([typeof(object), typeof(IntPtr)])!);
        var main = module.GetType("Terraria.Main");
        foreach (var instruction in new[]
        {
            Instruction.Create(OpCodes.Call, module.ImportReference(
                typeof(LegacyAudio).GetMethod(nameof(LegacyAudio.CollectUnderPressure))!)),
            Instruction.Create(OpCodes.Ldsfld, main.Fields.Single(field => field.Name == "dedServ")),
            Instruction.Create(OpCodes.Brtrue, entry),
            Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Ldarg_2),
            Instruction.Create(OpCodes.Call, Deferred(nameof(DeferredRawTextures<IDisposable>.ShouldDefer))),
            Instruction.Create(OpCodes.Brfalse, entry),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, textures),
            Instruction.Create(OpCodes.Ldarg_1),
            Instruction.Create(OpCodes.Ldsfld, main.Fields.Single(field => field.Name == "instance")),
            Instruction.Create(OpCodes.Callvirt, getDevice),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldftn, Get("GetFileStream")),
            Instruction.Create(OpCodes.Newobj, createOpen),
            Instruction.Create(OpCodes.Ldnull), Instruction.Create(OpCodes.Ldftn, dispatch),
            Instruction.Create(OpCodes.Newobj, createDispatch),
            Instruction.Create(OpCodes.Call, Deferred(nameof(DeferredRawTextures<IDisposable>.Register))),
            Instruction.Create(OpCodes.Ldc_I4_1), Instruction.Create(OpCodes.Ret)
        })
            il.InsertBefore(entry, instruction);

        foreach (var method in new[] { Get("GetTexture"),
                     module.GetType("Terraria.ModLoader.ModContent").Methods.Single(method => method.Name == "TryGetTexture") })
        {
            var lookup = method.Body.Instructions.Single(instruction => instruction.Operand is MethodReference called &&
                called.Name == "TryGetValue");
            lookup.OpCode = OpCodes.Call;
            lookup.Operand = Deferred(nameof(DeferredRawTextures<IDisposable>.TryGet));
        }

        var unload = Get("UnloadContent");
        var clear = unload.Body.Instructions.Single(instruction => instruction.Operand == textures &&
            instruction.Next.Operand is MethodReference called && called.Name == "Clear").Next;
        unload.Body.GetILProcessor().InsertBefore(clear, Instruction.Create(OpCodes.Dup));
        unload.Body.GetILProcessor().InsertBefore(clear,
            Instruction.Create(OpCodes.Call, Deferred(nameof(DeferredRawTextures<IDisposable>.Clear))));

        var memory = module.GetType("Terraria.ModLoader.Core.MemoryTracking");
        var estimate = memory.NestedTypes.SelectMany(type => type.Methods).Single(method =>
            method.Name.StartsWith("<Finish>", StringComparison.Ordinal) &&
            method.Parameters.Count == 1 && method.Parameters[0].ParameterType.FullName == texture.FullName);
        var resident = estimate.Body.Instructions[0];
        var estimateIL = estimate.Body.GetILProcessor();
        foreach (var instruction in new[]
        {
            Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Brtrue_S, resident),
            Instruction.Create(OpCodes.Ldc_I4_0), Instruction.Create(OpCodes.Ret)
        })
            estimateIL.InsertBefore(resident, instruction);
    }
}
