using LegacyTextureStreaming;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static partial class DesktopPatches
{
    private static void PatchManagedOnHooks(ModuleDefinition game, string output, IEnumerable<string> manifest)
    {
        var path = Path.Combine(output, "TerrariaHooks.dll");
        using var hooks = AssemblyDefinition.ReadAssembly(path, new ReaderParameters { InMemory = true });
        var keys = manifest.Select(line => line.Trim())
            .Where(line => line.Length != 0 && !line.StartsWith('#'))
            .Distinct(StringComparer.Ordinal).ToArray();
        foreach (var key in keys)
        {
            var parts = key.Split("::");
            if (parts.Length != 2 || !parts[0].StartsWith("On.Terraria.", StringComparison.Ordinal))
                throw new InvalidDataException($"Expected On.Terraria.Type::HookName, found {key}.");
            var type = hooks.MainModule.GetType(parts[0]) ??
                throw new InvalidDataException($"Hook type does not exist: {parts[0]}");
            var add = type.Methods.Single(method => method.Name == "add_" + parts[1]);
            var remove = type.Methods.Single(method => method.Name == "remove_" + parts[1]);
            var source = (MethodReference)add.Body.Instructions.Single(i => i.OpCode == OpCodes.Ldtoken).Operand;
            var target = game.GetType(source.DeclaringType.FullName).Methods.Single(method => method.FullName == source.FullName);
            var hook = type.NestedTypes.Single(nested => nested.Name == "hook_" + parts[1]);
            var orig = type.NestedTypes.Single(nested => nested.Name == "orig_" + parts[1]);
            if (!target.HasBody || target.IsConstructor || target.HasGenericParameters ||
                target.DeclaringType.HasGenericParameters || target.DeclaringType.IsValueType)
                throw new NotSupportedException($"Unsupported managed hook target: {target.FullName}");

            GenerateHookWrapper(target, orig, hook, key);
            RewriteAccessor(add, key, nameof(ManagedHookSlot.Add));
            RewriteAccessor(remove, key, nameof(ManagedHookSlot.Remove));
        }
        Write(hooks, path);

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
    }

    private static MethodReference ImportSlotMethod(ModuleDefinition module, string name) =>
        module.ImportReference(typeof(ManagedHookSlot).GetMethod(name)!);

    private static void RewriteAccessor(MethodDefinition accessor, string key, string operation) =>
        Rewrite(accessor, Instruction.Create(OpCodes.Ldstr, key), Instruction.Create(OpCodes.Ldarg_0),
            Instruction.Create(OpCodes.Call, ImportSlotMethod(accessor.Module, operation)), Instruction.Create(OpCodes.Ret));

    private static void GenerateHookWrapper(MethodDefinition target, TypeDefinition orig, TypeDefinition hook, string key)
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

        var slot = new FieldDefinition("Slot", FieldAttributes.Assembly | FieldAttributes.Static | FieldAttributes.InitOnly,
            module.ImportReference(typeof(ManagedHookSlot)));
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

        var initialize = AddMethod(bridge, ".cctor", MethodAttributes.Private | MethodAttributes.Static |
            MethodAttributes.SpecialName | MethodAttributes.RTSpecialName, module.TypeSystem.Void, []);
        var createLink = module.ImportReference(typeof(Func<Delegate, Delegate, Delegate>)
            .GetConstructor([typeof(object), typeof(IntPtr)])!);
        Rewrite(initialize,
            Instruction.Create(OpCodes.Ldstr, key), Instruction.Create(OpCodes.Call, ImportSlotMethod(module, nameof(ManagedHookSlot.For))),
            Instruction.Create(OpCodes.Dup), Instruction.Create(OpCodes.Stsfld, slot),
            Instruction.Create(OpCodes.Ldnull), Instruction.Create(OpCodes.Ldftn, originalCall),
            Instruction.Create(OpCodes.Newobj, createOrig),
            Instruction.Create(OpCodes.Ldnull), Instruction.Create(OpCodes.Ldftn, link),
            Instruction.Create(OpCodes.Newobj, createLink),
            Instruction.Create(OpCodes.Callvirt, ImportSlotMethod(module, nameof(ManagedHookSlot.Bind))),
            Instruction.Create(OpCodes.Ret));

        var noHook = Instruction.Create(OpCodes.Pop);
        Instruction[] Arguments() => (target.HasThis ? new[] { Instruction.Create(OpCodes.Ldarg_0) } : [])
            .Concat(LoadParameters(target)).ToArray();
        Rewrite(target, new[]
        {
            Instruction.Create(OpCodes.Ldsfld, slot),
            Instruction.Create(OpCodes.Callvirt, ImportSlotMethod(module, "get_Current")),
            Instruction.Create(OpCodes.Dup), Instruction.Create(OpCodes.Brfalse, noHook),
            Instruction.Create(OpCodes.Castclass, origType)
        }.Concat(Arguments()).Append(Instruction.Create(OpCodes.Callvirt, invokeOrig))
            .Append(Instruction.Create(OpCodes.Ret)).Append(noHook)
            .Concat(Arguments()).Append(Instruction.Create(OpCodes.Call, original)).Append(Instruction.Create(OpCodes.Ret)).ToArray());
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
