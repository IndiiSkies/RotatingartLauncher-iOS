using LegacyTextureStreaming;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static partial class DesktopPatches
{
    public static void ExtendLegacyHookProfile(string gamePath, string hooksPath, string manifestPath, string output)
    {
        if (Directory.Exists(output) || File.Exists(output)) throw new IOException("Use a new output directory.");
        using var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(gamePath))!);
        resolver.AddSearchDirectory(Path.GetDirectoryName(typeof(ManagedHookSlot).Assembly.Location)!);
        using var game = AssemblyDefinition.ReadAssembly(gamePath, new ReaderParameters { AssemblyResolver = resolver });
        using var hooks = AssemblyDefinition.ReadAssembly(hooksPath);
        if (game.Name.Name != "Terraria" || game.Name.Version != new Version(1,3,5,3))
            throw new InvalidDataException("Expected the prepared Legacy Terraria 1.3.5.3 assembly.");
        var existing = game.MainModule.GetTypes().Where(t => t.Name.StartsWith("<RALHook>", StringComparison.Ordinal))
            .SelectMany(t => t.Methods).Where(m => m.Name is ".cctor" or "Initialize")
            .SelectMany(m => m.Body.Instructions).Where(i => i.OpCode == OpCodes.Ldstr)
            .Select(i => (string)i.Operand).Where(s => s.StartsWith("On.", StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);
        if (existing.Count == 0) throw new InvalidDataException("Expected an existing managed hook profile; prepare a fresh profile instead.");
        var requested = manifestPath == "*" ? new[] { "*" } : File.ReadAllLines(manifestPath);
        var all = PrepareHookSurface(game.MainModule, hooks.MainModule, requested, existing, out var rejected);
        Directory.CreateDirectory(output);
        Write(game,Path.Combine(output,"tModLoader.Legacy.exe"));
        Write(hooks,Path.Combine(output,"TerrariaHooks.dll"));
        File.WriteAllLines(Path.Combine(output,"managed-hooks.txt"),all);
        File.WriteAllLines(Path.Combine(output,"unsupported-hooks.txt"), rejected);
        Console.WriteLine($"Prepared {all.Length} hooks; {rejected.Length} unsupported targets explicitly guarded.");
    }

    private static string[] PrepareHookSurface(ModuleDefinition game, ModuleDefinition hooks,
        IEnumerable<string> requested, HashSet<string> existing, out string[] rejected)
    {
        var keys = requested.Select(s => s.Trim()).Where(s => s.Length > 0 && !s.StartsWith('#')).ToHashSet(StringComparer.Ordinal);
        var complete = keys.Contains("*");
        var supported = new List<string>();
        var failures = new List<string>();
        var binders = new List<(string Key, MethodDefinition Binder)>();
        foreach (var type in hooks.GetTypes().Where(t => t.FullName.StartsWith("On.", StringComparison.Ordinal)).ToArray())
        foreach (var add in type.Methods.Where(m => m.Name.StartsWith("add_", StringComparison.Ordinal)).ToArray())
        {
            var name = add.Name[4..];
            var key = type.FullName + "::" + name;
            if (!complete && !keys.Contains(key) && !existing.Contains(key)) continue;
            var remove = type.Methods.Single(m => m.Name == "remove_" + name);
            string? reason = null;
            if (!existing.Contains(key))
            {
                var source = add.Body.Instructions.Where(i => i.OpCode == OpCodes.Ldtoken)
                    .Select(i => i.Operand).OfType<MethodReference>().SingleOrDefault();
                var target = source is null ? null : game.GetType(source.DeclaringType.FullName)?.Methods.SingleOrDefault(m => m.FullName == source.FullName);
                reason = target is null ? "target not present in this game assembly" :
                    target.IsConstructor ? "constructor hooks require separate preparation" :
                    !target.HasBody ? "target has no managed body" :
                    target.HasGenericParameters || target.DeclaringType.HasGenericParameters ? "generic target" :
                    target.DeclaringType.IsValueType ? "value-type receiver" : null;
                if (reason is null)
                    binders.Add((key, GenerateHookWrapper(target!, type.NestedTypes.Single(t => t.Name == "orig_" + name),
                        type.NestedTypes.Single(t => t.Name == "hook_" + name), key, prepared: true)));
            }
            if (reason is not null)
            {
                var message = $"Managed hook {key} is unsupported: {reason}.";
                failures.Add(message);
                Rewrite(add, Instruction.Create(OpCodes.Ldstr, message), Instruction.Create(OpCodes.Newobj,
                    hooks.ImportReference(typeof(NotSupportedException).GetConstructor([typeof(string)])!)), Instruction.Create(OpCodes.Throw));
                Rewrite(remove, Instruction.Create(OpCodes.Ret));
                continue;
            }
            supported.Add(key);
            RewriteAccessor(add, key, nameof(ManagedHookSlot.Add));
            RewriteAccessor(remove, key, nameof(ManagedHookSlot.Remove));
        }
        if (!complete && keys.Except(supported).Any()) throw new InvalidDataException("Requested hook could not be prepared: " + string.Join(", ", keys.Except(supported)));
        if (binders.Count > 0)
        {
            var registry = new TypeDefinition("", "<RALPreparedHooks>", TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed, game.TypeSystem.Object);
            game.Types.Add(registry);
            var initialize = AddMethod(registry, "Register", MethodAttributes.Assembly | MethodAttributes.Static, game.TypeSystem.Void, []);
            foreach (var batch in binders.Chunk(128))
            {
                var chunk = AddMethod(registry, "Register" + registry.Methods.Count, MethodAttributes.Private | MethodAttributes.Static, game.TypeSystem.Void, []);
                foreach (var (key, binder) in batch)
                {
                    chunk.Body.Instructions.Add(Instruction.Create(OpCodes.Ldstr, key));
                    chunk.Body.Instructions.Add(Instruction.Create(OpCodes.Ldtoken, binder.DeclaringType));
                    chunk.Body.Instructions.Add(Instruction.Create(OpCodes.Call, game.ImportReference(typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!)));
                    chunk.Body.Instructions.Add(Instruction.Create(OpCodes.Call, ImportSlotMethod(game, nameof(ManagedHookSlot.RegisterPrepared))));
                }
                chunk.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
                initialize.Body.Instructions.Add(Instruction.Create(OpCodes.Call, chunk));
            }
            initialize.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
            game.EntryPoint.Body.GetILProcessor().InsertBefore(game.EntryPoint.Body.Instructions[0], Instruction.Create(OpCodes.Call, initialize));
        }
        rejected = failures.Order(StringComparer.Ordinal).ToArray();
        return supported.Order(StringComparer.Ordinal).ToArray();
    }
}
