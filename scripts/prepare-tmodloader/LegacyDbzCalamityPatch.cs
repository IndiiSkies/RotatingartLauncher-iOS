using Mono.Cecil;
using Mono.Cecil.Cil;

internal static partial class DesktopPatches
{
    public static void PrepareLegacyDbzCalamity(string source, string output) =>
        LegacyModArchive.Rewrite(source, output,
            "BC2B50BBEFC18CD307665D4D7E8712C1FC452023C0A0FDC39B9A100CE5BC173E",
            "dbzcalamity.FNA.dll", module =>
            {
                var mod = module.GetType("dbzcalamity.dbzcalamity");
                var load = mod.Methods.Single(method => method.Name == "Load");
                var instructions = load.Body.Instructions;
                var start = instructions.Single(instruction => instruction.Operand is MethodReference method &&
                    method.DeclaringType.FullName == "Terraria.ModLoader.MonoModHooks" &&
                    method.Name == "RequestNativeAccess");
                var end = instructions.Single(instruction => instruction.OpCode == OpCodes.Stsfld &&
                    instruction.Operand is FieldReference field && field.Name == "TransBlockHook");
                if (end.Next.OpCode != OpCodes.Ret || instructions.IndexOf(start) >= instructions.IndexOf(end))
                    throw new InvalidDataException("Unexpected dbzcalamity hook setup.");

                // Preserve hotkeys, shader setup and the dedicated-server branch target.
                // Only the transformation exclusivity detour is disabled on iOS.
                for (var instruction = start; instruction != end.Next; instruction = instruction.Next)
                {
                    instruction.OpCode = OpCodes.Nop;
                    instruction.Operand = null;
                }
            });
}
