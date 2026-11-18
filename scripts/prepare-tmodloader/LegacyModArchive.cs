using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Mono.Cecil;

internal static class LegacyModArchive
{
    private sealed record Entry(string Name, int Length, byte[] Data);

    public static void Rewrite(string source, string output, string expectedHash, string assemblyName,
        Action<ModuleDefinition> transform)
    {
        using var input = File.OpenRead(source);
        if (Convert.ToHexString(SHA256.HashData(input)) != expectedHash)
            throw new InvalidDataException("Unexpected Legacy mod archive.");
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
            if (header.Name == Path.ChangeExtension(assemblyName, ".pdb") || header.Name == assemblyName + ".mdb")
                continue;
            entries.Add(header.Name == assemblyName
                ? RewriteAssembly(assemblyName, data, header.Length, transform)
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

    private static Entry RewriteAssembly(string assemblyName, byte[] data, int length, Action<ModuleDefinition> transform)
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
        transform(assembly.MainModule);
        using var image = new MemoryStream(length);
        assembly.Write(image);
        image.Position = 0;
        using var compressed = new MemoryStream();
        using (var deflate = new DeflateStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            image.CopyTo(deflate);
        return new Entry(assemblyName, checked((int)image.Length), compressed.ToArray());
    }

}
