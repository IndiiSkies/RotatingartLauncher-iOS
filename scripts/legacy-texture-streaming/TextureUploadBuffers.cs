using System.Buffers;

namespace LegacyTextureStreaming;

// Keep texture staging separate from the process-wide pool: that pool can retain
// large buffers in every worker's thread-local cache after mod loading finishes.
internal static class TextureUploadBuffers
{
    internal const int BatchBytes = 512 * 1024;
    internal const int SmallBytes = 128 * 1024;
    internal const int QueuedSmallUploads = 4;

    // One retained array per bucket, shared across workers. Oversized requests
    // aren't retained. In-flight uploads still own their arrays until completion.
    private static readonly ArrayPool<byte> Pool = ArrayPool<byte>.Create(BatchBytes, 1);

    internal static byte[] Rent(int minimumLength) => Pool.Rent(minimumLength);
    internal static void Return(byte[] buffer) => Pool.Return(buffer);
}
