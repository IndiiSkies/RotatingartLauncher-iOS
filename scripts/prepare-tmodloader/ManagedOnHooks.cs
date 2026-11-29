using LegacyTextureStreaming;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static partial class DesktopPatches
{
    private static void PatchManagedOnHooks(ModuleDefinition game, string output, IEnumerable<string> manifest)
    {
        var path = Path.Combine(output, "TerrariaHooks.dll");
        using var hooks = AssemblyDefinition.ReadAssembly(path, new ReaderParameters { InMemory = true });

        var loader = game.GetType("Terraria.ModLoader.ModLoader");
        var clearAll = ImportSlotMethod(game, nameof(ManagedHookSlot.ClearAll));
        var unloadContent = loader.Methods.Single(method => method.Name == "do_Unload");
        var disposeMods = unloadContent.Body.Instructions.Single(instruction =>
            instruction.Operand is MethodReference method && method.Name == "UnloadModContent");
        unloadContent.Body.GetILProcessor().InsertAfter(disposeMods, Instruction.Create(OpCodes.Call, clearAll));

        // Clear on the error exit too, in case mod teardown threw.
        var unload = loader.Methods.Single(method => method.Name == "Unload");
        var exit = unload.Body.Instructions.Single(instruction => instruction.OpCode == OpCodes.Ret);
        unload.Body.GetILProcessor().InsertBefore(exit, Instruction.Create(OpCodes.Call, clearAll));
        PrepareHookSurface(game, hooks.MainModule, manifest, new HashSet<string>(StringComparer.Ordinal), out var rejected);
        File.WriteAllLines(Path.Combine(output, "unsupported-hooks.txt"), rejected);
        Write(hooks, path);

    }

    private static MethodReference ImportSlotMethod(ModuleDefinition module, string name) =>
        module.ImportReference(typeof(ManagedHookSlot).GetMethod(name)!);

    private static void RewriteAccessor(MethodDefinition accessor, string key, string operation) =>
        Rewrite(accessor, Instruction.Create(OpCodes.Ldstr, key), Instruction.Create(OpCodes.Ldarg_0),
            Instruction.Create(OpCodes.Call, ImportSlotMethod(accessor.Module, operation)), Instruction.Create(OpCodes.Ret));

    private static MethodDefinition GenerateHookWrapper(MethodDefinition target, TypeDefinition orig, TypeDefinition hook, string key, bool prepared = false)
    {
        var module = target.Module;
        var origType = module.ImportReference(orig);
        var hookType = module.ImportReference(hook);
        MethodReference DelegateMethod(TypeDefinition type, string name) =>
            module.ImportReference(type.Methods.Single(method => method.Name == name));
        var origInvoke = orig.Methods.Single(method => method.Name == "Invoke");
        var invokeOrig = DelegateMethod(orig, "Invoke");
        var invokeHook = DelegateMethod(hook, "Invoke");
        var createOrig = DelegateMethod(orig, ".ctor");

        var original = CopyOriginalBody(target);
        var bridge = new TypeDefinition("", "<RALHook>" + orig.Name, TypeAttributes.NestedPrivate | TypeAttributes.Sealed,
            module.TypeSystem.Object);
        target.DeclaringType.NestedTypes.Add(bridge);

        var slot = new FieldDefinition("Slot", FieldAttributes.Assembly | FieldAttributes.Static | (prepared ? 0 : FieldAttributes.InitOnly),
            module.ImportReference(typeof(ManagedHookSlot)));
        var chain = new FieldDefinition("Chain", FieldAttributes.Assembly | FieldAttributes.Static, origType);
        if (prepared) bridge.Fields.Add(chain);
        var next = new FieldDefinition("Next", FieldAttributes.Private | FieldAttributes.InitOnly, origType);
        var callback = new FieldDefinition("Callback", FieldAttributes.Private | FieldAttributes.InitOnly, hookType);
        bridge.Fields.Add(slot);
        bridge.Fields.Add(next);
        bridge.Fields.Add(callback);

        var originalCall = AddMethod(bridge, "Original", MethodAttributes.Private | MethodAttributes.Static,
            target.ReturnType, origInvoke.Parameters.Select(p => module.ImportReference(p.ParameterType)));
        Rewrite(originalCall, LoadParameters(originalCall).Append(Instruction.Create(OpCodes.Call, original))
            .Append(Instruction.Create(OpCodes.Ret)).ToArray());

        var constructor = AddMethod(bridge, ".ctor", MethodAttributes.Private | MethodAttributes.SpecialName |
            MethodAttributes.RTSpecialName, module.TypeSystem.Void, [origType, hookType]);
        Rewrite(constructor,
            Instruction.Create(OpCodes.Ldarg_0),
            Instruction.Create(OpCodes.Call, module.ImportReference(typeof(object).GetConstructor(Type.EmptyTypes)!)),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Stfld, next),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_2), Instruction.Create(OpCodes.Stfld, callback),
            Instruction.Create(OpCodes.Ret));

        var invoke = AddMethod(bridge, "Invoke", MethodAttributes.Private, target.ReturnType,
            originalCall.Parameters.Select(p => p.ParameterType));
        Rewrite(invoke, new[]
        {
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, callback),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, next)
        }.Concat(LoadParameters(invoke)).Append(Instruction.Create(OpCodes.Callvirt, invokeHook))
            .Append(Instruction.Create(OpCodes.Ret)).ToArray());

        var delegateType = module.ImportReference(typeof(Delegate));
        var link = AddMethod(bridge, "Link", MethodAttributes.Private | MethodAttributes.Static, delegateType,
            [delegateType, delegateType]);
        Rewrite(link, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Castclass, origType),
            Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Castclass, hookType),
            Instruction.Create(OpCodes.Newobj, constructor), Instruction.Create(OpCodes.Ldftn, invoke),
            Instruction.Create(OpCodes.Newobj, createOrig), Instruction.Create(OpCodes.Ret));

        MethodDefinition? updateChain = null;
        if (prepared)
        {
            updateChain = AddMethod(bridge, "Publish", MethodAttributes.Private | MethodAttributes.Static,
                module.TypeSystem.Void, [delegateType]);
            Rewrite(updateChain, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Castclass, origType),
                Instruction.Create(OpCodes.Volatile), Instruction.Create(OpCodes.Stsfld, chain), Instruction.Create(OpCodes.Ret));
        }
        var initialize = AddMethod(bridge, prepared ? "Initialize" : ".cctor", MethodAttributes.Private | MethodAttributes.Static |
            (prepared ? 0 : MethodAttributes.SpecialName | MethodAttributes.RTSpecialName), module.TypeSystem.Void, []);
        var createLink = module.ImportReference(typeof(Func<Delegate, Delegate, Delegate>)
            .GetConstructor([typeof(object), typeof(IntPtr)])!);
        var setup = new List<Instruction>
        {
            Instruction.Create(OpCodes.Ldstr, key), Instruction.Create(OpCodes.Call, ImportSlotMethod(module, nameof(ManagedHookSlot.For))),
            Instruction.Create(OpCodes.Dup), Instruction.Create(OpCodes.Stsfld, slot),
            Instruction.Create(OpCodes.Ldnull), Instruction.Create(OpCodes.Ldftn, originalCall),
            Instruction.Create(OpCodes.Newobj, createOrig),
            Instruction.Create(OpCodes.Ldnull), Instruction.Create(OpCodes.Ldftn, link),
            Instruction.Create(OpCodes.Newobj, createLink)
        };
        if (prepared)
        {
            setup.AddRange([
                Instruction.Create(OpCodes.Ldnull), Instruction.Create(OpCodes.Ldftn, updateChain!),
                Instruction.Create(OpCodes.Newobj, module.ImportReference(typeof(Action<Delegate>).GetConstructor([typeof(object), typeof(IntPtr)])!))
            ]);
        }
        setup.Add(Instruction.Create(OpCodes.Callvirt, ImportSlotMethod(module, prepared ? nameof(ManagedHookSlot.BindPublished) : nameof(ManagedHookSlot.Bind))));
        setup.Add(Instruction.Create(OpCodes.Ret));
        Rewrite(initialize, setup.ToArray());

        var noHook = Instruction.Create(OpCodes.Pop);
        Instruction[] Arguments() => (target.HasThis ? new[] { Instruction.Create(OpCodes.Ldarg_0) } : [])
            .Concat(LoadParameters(target)).ToArray();
        var readChain = prepared
            ? new[] { Instruction.Create(OpCodes.Volatile), Instruction.Create(OpCodes.Ldsfld, chain) }
            : new[] { Instruction.Create(OpCodes.Ldsfld, slot), Instruction.Create(OpCodes.Callvirt, ImportSlotMethod(module, "get_Current")) };
        Rewrite(target, readChain.Concat(new[]
        {
            Instruction.Create(OpCodes.Dup), Instruction.Create(OpCodes.Brfalse, noHook),
            Instruction.Create(OpCodes.Castclass, origType)
        }).Concat(Arguments()).Append(Instruction.Create(OpCodes.Callvirt, invokeOrig))
            .Append(Instruction.Create(OpCodes.Ret)).Append(noHook)
            .Concat(Arguments()).Append(Instruction.Create(OpCodes.Call, original)).Append(Instruction.Create(OpCodes.Ret)).ToArray());
        return initialize;
    }

    private static MethodDefinition AddMethod(TypeDefinition owner, string name, MethodAttributes attributes,
        TypeReference result, IEnumerable<TypeReference> arguments)
    {
        var method = new MethodDefinition(name, attributes, result);
        foreach (var type in arguments)
            method.Parameters.Add(new ParameterDefinition(type));
        owner.Methods.Add(method);
        return method;
    }

    private static IEnumerable<Instruction> LoadParameters(MethodDefinition method) =>
        method.Parameters.Select(parameter => Instruction.Create(OpCodes.Ldarg, parameter));

    private static MethodDefinition CopyOriginalBody(MethodDefinition target)
    {
        var original = AddMethod(target.DeclaringType, "<RALOriginal>" + target.Name,
            MethodAttributes.Private | (target.IsStatic ? MethodAttributes.Static : 0),
            target.ReturnType, target.Parameters.Select(p => p.ParameterType));
        var body = target.Body;
        var receiver = target.HasThis ? body.ThisParameter : null;
        var copy = original.Body;
        copy.InitLocals = body.InitLocals;
        copy.MaxStackSize = body.MaxStackSize;
        foreach (var local in body.Variables)
            copy.Variables.Add(local);
        foreach (var handler in body.ExceptionHandlers)
            copy.ExceptionHandlers.Add(handler);
        foreach (var instruction in body.Instructions)
        {
            if (instruction.Operand is ParameterDefinition parameter)
                instruction.Operand = parameter == receiver ? copy.ThisParameter : original.Parameters[parameter.Index];
            copy.Instructions.Add(instruction);
        }
        target.Body = new MethodBody(target);
        return original;
    }
}
