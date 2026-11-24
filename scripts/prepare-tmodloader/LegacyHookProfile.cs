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
            .SelectMany(t => t.Methods).Where(m => m.Name == ".cctor")
            .SelectMany(m => m.Body.Instructions).Where(i => i.OpCode == OpCodes.Ldstr)
            .Select(i => (string)i.Operand).Where(s => s.StartsWith("On.Terraria.", StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);
        if (existing.Count == 0) throw new InvalidDataException("Expected an existing managed hook profile; prepare a fresh profile instead.");
        var required = File.ReadAllLines(manifestPath).Select(s => s.Trim()).Where(s => s.Length > 0 && !s.StartsWith('#')).ToHashSet(StringComparer.Ordinal);
        var all = existing.Union(required).Order(StringComparer.Ordinal).ToArray();
        foreach (var key in all)
        {
            var parts = key.Split("::");
            if (parts.Length != 2 || !parts[0].StartsWith("On.Terraria.", StringComparison.Ordinal)) throw new InvalidDataException("Invalid hook target: " + key);
            var type = hooks.MainModule.GetType(parts[0]) ?? throw new InvalidDataException("Missing hook type: " + key);
            var add = type.Methods.Single(m => m.Name == "add_" + parts[1]);
            var remove = type.Methods.Single(m => m.Name == "remove_" + parts[1]);
            if (!existing.Contains(key))
            {
                var source = (MethodReference)add.Body.Instructions.Single(i => i.OpCode == OpCodes.Ldtoken && i.Operand is MethodReference).Operand;
                var target = game.MainModule.GetType(source.DeclaringType.FullName).Methods.Single(m => m.FullName == source.FullName);
                if (!target.HasBody || target.IsConstructor || target.HasGenericParameters || target.DeclaringType.HasGenericParameters || target.DeclaringType.IsValueType)
                    throw new NotSupportedException("Unsupported managed hook target: " + target.FullName);
                GenerateHookWrapper(target, type.NestedTypes.Single(t => t.Name == "orig_"+parts[1]), type.NestedTypes.Single(t => t.Name == "hook_"+parts[1]), key);
            }
            RewriteAccessor(add,key,nameof(ManagedHookSlot.Add));
            RewriteAccessor(remove,key,nameof(ManagedHookSlot.Remove));
        }
        Directory.CreateDirectory(output);
        Write(game,Path.Combine(output,"tModLoader.Legacy.exe"));
        Write(hooks,Path.Combine(output,"TerrariaHooks.dll"));
        File.WriteAllLines(Path.Combine(output,"managed-hooks.txt"),all);
        Console.WriteLine($"Preserved {existing.Count} managed hooks; added {all.Length-existing.Count}; all {required.Count} requested targets covered.");
    }
}
