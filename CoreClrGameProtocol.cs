#if RAL_CORECLR_EXPERIMENT || RAL_CORECLR_HOST
using System.Text.Json.Serialization;

namespace RotatingArtLauncher;

internal sealed record CoreClrGameRequest(string AssemblyPath, string SaveDirectory, bool Performance, bool Hdr, ulong PhysicalMemory)
{
    public int ProtocolVersion { get; init; } = 1;
}

[JsonSerializable(typeof(CoreClrGameRequest))]
internal partial class CoreClrProtocolJsonContext : JsonSerializerContext { }
#endif
