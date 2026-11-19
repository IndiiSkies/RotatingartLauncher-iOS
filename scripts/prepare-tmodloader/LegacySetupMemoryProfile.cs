using LegacyTextureStreaming;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static partial class DesktopPatches
{
    private static void PatchLegacySetupMemoryProfile(ModuleDefinition module)
    {
        var content = module.GetType("Terraria.ModLoader.ModContent");
        var log = module.GetType("Terraria.ModLoader.Logging").Methods.Single(method => method.Name == "get_tML");
        var info = module.GetMemberReferences().Single(reference => reference.FullName ==
            "System.Void log4net.ILog::Info(System.Object)");
        var snapshot = module.ImportReference(typeof(LegacySetupMemoryProfile).GetMethod(
            nameof(LegacySetupMemoryProfile.Snapshot))!);
        var getName = module.GetType("Terraria.ModLoader.Mod").Methods.Single(method => method.Name == "get_Name");

        void MeasureCalls(MethodDefinition method, Instruction[] calls, Func<Instruction, string> describe, bool isModCallback = false)
        {
            var il = method.Body.GetILProcessor();
            Instruction[] Message(string phase, string subject) =>
            [
                Instruction.Create(OpCodes.Call, log),
                Instruction.Create(OpCodes.Ldstr, phase + " " + subject),
                ..(isModCallback
                    ? new[] { Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Callvirt, getName) }
                    : new[] { Instruction.Create(OpCodes.Ldstr, "") }),
                Instruction.Create(OpCodes.Call, snapshot),
                Instruction.Create(OpCodes.Callvirt, (MethodReference)info)
            ];

            foreach (var call in calls)
            {
                var description = describe(call);
                var next = call.Next;
                foreach (var instruction in Message("before", description))
                    il.InsertBefore(call, instruction);
                foreach (var instruction in Message("after", description))
                    il.InsertBefore(next, instruction);
            }
        }

        var load = content.Methods.Single(method => method.Name == "Load");
        var resize = content.Methods.Single(method => method.Name == "ResizeArrays");
        var passes = load.Body.Instructions.Where(instruction => instruction.Operand == resize).ToArray();
        if (passes.Length != 2)
            throw new InvalidDataException("Expected the baseline and Fargo content resize calls.");
        MeasureCalls(load, passes, call => call == passes[0] ? "baseline ResizeArrays" : "Fargo ResizeArrays");

        var resizers = resize.Body.Instructions.Where(instruction => instruction.Operand is MethodReference target &&
            target.DeclaringType.Namespace.StartsWith("Terraria", StringComparison.Ordinal) &&
            target.Name is not "get_Instance").ToArray();
        MeasureCalls(resize, resizers, call => ((MethodReference)call.Operand).DeclaringType.Name + "." +
            ((MethodReference)call.Operand).Name);

        var setup = content.NestedTypes.SelectMany(type => type.Methods).Single(method => method.HasBody &&
            method.Body.Instructions.Any(instruction => instruction.Operand is MethodReference target &&
                target.Name == "PostSetupContent"));
        var callbacks = setup.Body.Instructions.Where(instruction => instruction.Operand is MethodReference target &&
            target.Name is "SetupContent" or "PostSetupContent").ToArray();
        MeasureCalls(setup, callbacks, call => ((MethodReference)call.Operand).Name, isModCallback: true);
    }
}
