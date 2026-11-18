using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class LegacyCalamityPatch
{
    private const string ArchiveHash = "39E2C38ECC7314A61A18F1251FEFAF5B2BE5AEDF9B9C85723E344A5932914B3C";
    private const string FnaAssembly = "CalamityMod.FNA.dll";

    private sealed record Entry(string Name, int Length, byte[] Data);

    public static void Apply(string source, string output, bool keepOnHooks = false, bool optimizeBossEffects = false)
    {
        using var input = File.OpenRead(source);
        if (Convert.ToHexString(SHA256.HashData(input)) != ArchiveHash)
            throw new InvalidDataException("Expected the original Legacy Calamity Mod v1.5.1.6 archive.");
        input.Position = 4;
        using var reader = new BinaryReader(input, Encoding.UTF8);
        var loaderVersion = reader.ReadString();
        input.Seek(20 + 256 + sizeof(int), SeekOrigin.Current);
        var name = reader.ReadString();
        var version = reader.ReadString();
        var headers = new (string Name, int Length, int PackedLength)[reader.ReadInt32()];
        for (var i = 0; i < headers.Length; i++)
            headers[i] = (reader.ReadString(), reader.ReadInt32(), reader.ReadInt32());

        var entries = new List<Entry>(headers.Length);
        foreach (var header in headers)
        {
            var data = reader.ReadBytes(header.PackedLength);
            if (header.Name is "CalamityMod.FNA.pdb" or "CalamityMod.FNA.dll.mdb")
                continue;
            entries.Add(header.Name == FnaAssembly
                ? RewriteAssembly(data, header.Length, keepOnHooks, optimizeBossEffects)
                : new Entry(header.Name, header.Length, data));
        }

        using var payload = new MemoryStream();
        using (var writer = new BinaryWriter(payload, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(name);
            writer.Write(version);
            writer.Write(entries.Count);
            foreach (var entry in entries)
            {
                writer.Write(entry.Name);
                writer.Write(entry.Length);
                writer.Write(entry.Data.Length);
            }
            foreach (var entry in entries)
                writer.Write(entry.Data);
        }

        var body = payload.GetBuffer().AsSpan(0, checked((int)payload.Length));
        using var destination = new BinaryWriter(new FileStream(output, FileMode.CreateNew));
        destination.Write("TMOD"u8);
        destination.Write(loaderVersion);
        destination.Write(SHA1.HashData(body));
        destination.Write(new byte[256]); // Modified archives cannot keep their original browser signature.
        destination.Write(body.Length);
        destination.Write(body);
    }

    private static Entry RewriteAssembly(byte[] data, int length, bool keepOnHooks, bool optimizeBossEffects)
    {
        using var packed = new MemoryStream(data, writable: false);
        using var decoded = new MemoryStream(length);
        if (data.Length == length)
        {
            packed.CopyTo(decoded);
        }
        else
        {
            using var inflate = new DeflateStream(packed, CompressionMode.Decompress);
            inflate.CopyTo(decoded);
        }
        decoded.Position = 0;
        using var assembly = AssemblyDefinition.ReadAssembly(decoded);
        var changes = assembly.MainModule.GetType("CalamityMod.ILEditing.ILChanges");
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
            OptimizeSupremeCalamitasSky(assembly.MainModule);

        using var image = new MemoryStream(length);
        assembly.Write(image);
        image.Position = 0;
        using var compressed = new MemoryStream();
        using (var deflate = new DeflateStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            image.CopyTo(deflate);
        return new Entry(FnaAssembly, checked((int)image.Length), compressed.ToArray());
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
