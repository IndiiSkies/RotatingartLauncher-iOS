using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace LegacyTextureStreaming;

public static class LegacyAudio
{
    private static long nextPressureCollection;

    public static void CollectUnderPressure()
    {
        if (OperatingSystem.IsIOS() && Environment.TickCount64 >= nextPressureCollection &&
            AvailableMemory() < 192 * 1024 * 1024)
        {
            // Leave room for the next decoder and the native SoundEffect copy.
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true);
            nextPressureCollection = Environment.TickCount64 + 1500;
        }
    }

    public static byte[] DecodeVorbis(long frames, int channels, Func<float[], int, int, int> read)
    {
        CollectUnderPressure();
        var output = new byte[checked((int)(frames * channels * sizeof(short)))];
        var samples = ArrayPool<float>.Shared.Rent(4096);
        try
        {
            var batchSize = samples.Length - samples.Length % channels;
            for (var offset = 0; offset < output.Length;)
            {
                var count = read(samples, 0, Math.Min(batchSize, (output.Length - offset) / sizeof(short)));
                if (count == 0)
                    break;
                for (var index = 0; index < count; index++)
                {
                    BinaryPrimitives.WriteInt16LittleEndian(output.AsSpan(offset), (short)(samples[index] * 32767f));
                    offset += sizeof(short);
                }
            }
            return output;
        }
        finally
        {
            ArrayPool<float>.Shared.Return(samples);
        }
    }

    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "os_proc_available_memory")]
    private static extern nuint AvailableMemory();
}
