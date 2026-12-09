using System.Globalization;
using System.Runtime.InteropServices;

namespace RotatingArtLauncher;

internal sealed class CoreClrMemoryMonitor : IDisposable
{
    [DllImport("__Internal", EntryPoint = "RAL_CoreClrHeapBudget")]
    internal static extern ulong HeapBudget();
    [DllImport("__Internal", EntryPoint = "RAL_CoreClrMemorySnapshot")]
    private static extern void Snapshot(out ulong footprint, out ulong headroom);
    private readonly StreamWriter writer;
    private readonly Timer timer;
    private readonly object gate = new();
    private bool disposed;

    internal CoreClrMemoryMonitor(string saveDirectory)
    {
        var directory = Path.Combine(saveDirectory, "Logs");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "ral-coreclr-memory.log");
        if (File.Exists(path)) File.Move(path, path + ".previous", overwrite: true);
        writer = new StreamWriter(path, append: false) { AutoFlush = true };
        writer.WriteLine("CoreCLR only: managed heap limit {0} MiB. Process totals also include Mono/UIKit, Metal and native JIT memory.", HeapBudget() >> 20);
        timer = new Timer(_ => Sample(), null, TimeSpan.Zero, TimeSpan.FromSeconds(2));
    }

    private void Sample()
    {
        lock (gate)
        {
            if (disposed) return;
            try
            {
                if (writer.BaseStream.Position >= 512 * 1024) return;
                Snapshot(out var footprint, out var headroom);
                var info = GC.GetGCMemoryInfo();
                writer.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"{DateTimeOffset.Now:O} footprint_mib={footprint >> 20} headroom_mib={headroom >> 20} managed_live_mib={GC.GetTotalMemory(false) >> 20} gc_committed_mib={info.TotalCommittedBytes >> 20} gc_budget_mib={info.TotalAvailableMemoryBytes >> 20} gen2={GC.CollectionCount(2)}"));
            }
            catch (Exception) { /* Diagnostics must not interrupt the game. */ }
        }
    }

    public void Dispose()
    {
        timer.Dispose();
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            writer.Dispose();
        }
    }
}
