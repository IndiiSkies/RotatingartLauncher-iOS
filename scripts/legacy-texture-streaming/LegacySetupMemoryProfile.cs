using System.Runtime.InteropServices;

namespace LegacyTextureStreaming;

public static class LegacySetupMemoryProfile
{
    public static string Snapshot(string phase, string subject)
    {
        var headroom = OperatingSystem.IsIOS() ? (long)AvailableMemory() >> 20 : -1;
        return $"RAL setup memory {DateTime.Now:HH:mm:ss.fff} {phase} {subject}: " +
            $"headroom={headroom} MiB managed={GC.GetTotalMemory(false) >> 20} MiB " +
            $"allocated={GC.GetTotalAllocatedBytes() >> 20} MiB fullGC={GC.CollectionCount(GC.MaxGeneration)}";
    }

    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "os_proc_available_memory")]
    private static extern nuint AvailableMemory();
}
