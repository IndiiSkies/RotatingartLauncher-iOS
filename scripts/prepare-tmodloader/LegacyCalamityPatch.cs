using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class LegacyCalamityPatch
{
    private const string ArchiveHash = "39E2C38ECC7314A61A18F1251FEFAF5B2BE5AEDF9B9C85723E344A5932914B3C";
    private const string FnaAssembly = "CalamityMod.FNA.dll";

    public static void Apply(string source, string output, bool keepOnHooks = false, bool optimizeBossEffects = false) =>
        LegacyModArchive.Rewrite(source, output, ArchiveHash, FnaAssembly,
            module => RewriteAssembly(module, keepOnHooks, optimizeBossEffects));

    private static void RewriteAssembly(ModuleDefinition module, bool keepOnHooks, bool optimizeBossEffects)
    {
        var changes = module.GetType("CalamityMod.ILEditing.ILChanges");
        foreach (var name in new[] { "Load", "Unload" })
        {
            var method = changes.Methods.Single(candidate => candidate.Name == name);
            var prefix = name == "Load" ? "add_" : "remove_";
            var registrations = method.Body.Instructions.Where(instruction =>
                instruction.OpCode == OpCodes.Call && instruction.Operand is MethodReference target &&
                target.Name.StartsWith(prefix, StringComparison.Ordinal) &&
                ((!keepOnHooks && target.DeclaringType.FullName.StartsWith("On.Terraria.", StringComparison.Ordinal)) ||
                 target.DeclaringType.FullName.StartsWith("IL.Terraria.", StringComparison.Ordinal))).ToArray();
            if (registrations.Length != (keepOnHooks ? 34 : 49))
                throw new InvalidDataException($"Unexpected Calamity hook count in {name}.");

            foreach (var registration in registrations)
            {
                var create = registration.Previous;
                var methodPointer = create.Previous;
                var instance = methodPointer.Previous;
                if (create.OpCode != OpCodes.Newobj || methodPointer.OpCode != OpCodes.Ldftn ||
                    instance.OpCode != OpCodes.Ldnull)
                    throw new InvalidDataException($"Unexpected Calamity hook IL in {name}.");
                foreach (var instruction in new[] { instance, methodPointer, create, registration })
                {
                    instruction.OpCode = OpCodes.Nop;
                    instruction.Operand = null;
                }
            }
        }

        if (optimizeBossEffects)
            OptimizeSupremeCalamitasSky(module);
    }

    private static void OptimizeSupremeCalamitasSky(ModuleDefinition module)
    {
        var sky = module.GetType("CalamityMod.Skies.SCalSky");
        var draw = sky.Methods.Single(method => method.Name == "Draw");
        var drawBody = draw.Body.Instructions;
        var cinderTexture = drawBody.Single(instruction => instruction.OpCode == OpCodes.Ldstr &&
            (string)instruction.Operand == "CalamityMod/ExtraTextures/CalamitasCinder");
        var skipTint = drawBody.Where(instruction => instruction.Operand == cinderTexture).ToArray();
        if (skipTint.Length != 2 || drawBody.Last().OpCode != OpCodes.Ret)
            throw new InvalidDataException("Unexpected Supreme Calamitas sky draw instructions.");

        // Draw screen-space cinders in the same depth pass as the tint.
        skipTint[0].OpCode = OpCodes.Blt_Un;
        skipTint[1].OpCode = OpCodes.Bge_Un;
        foreach (var branch in skipTint)
            branch.Operand = drawBody.Last();

        var update = sky.Methods.Single(method => method.Name == "Update");
        var speed = sky.Methods.Single(method => method.Name == "get_CinderSpeed");
        var speedCalls = update.Body.Instructions.Where(instruction => instruction.Operand == speed).ToArray();
        var initializeLoop = update.Body.Instructions.Single(instruction => instruction.Offset == 0x0112);
        if (speed.HasThis || speedCalls.Length != 2 || initializeLoop.OpCode != OpCodes.Ldc_I4_0)
            throw new InvalidDataException("Unexpected Supreme Calamitas sky update instructions.");

        // Speed depends on boss state and scans NPC slots. Evaluate it once per sky update.
        var cinderSpeed = new VariableDefinition(module.TypeSystem.Single);
        update.Body.Variables.Add(cinderSpeed);
        var il = update.Body.GetILProcessor();
        initializeLoop.OpCode = OpCodes.Call;
        initializeLoop.Operand = speed;
        var saveSpeed = Instruction.Create(OpCodes.Stloc, cinderSpeed);
        il.InsertAfter(initializeLoop, saveSpeed);
        il.InsertAfter(saveSpeed, Instruction.Create(OpCodes.Ldc_I4_0));
        foreach (var call in speedCalls)
        {
            call.OpCode = OpCodes.Ldloc;
            call.Operand = cinderSpeed;
        }
    }
}
