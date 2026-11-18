using System.Runtime.InteropServices;

namespace LegacyTextureStreaming;

public static class LegacyPlatform
{
    public static void OpenWebLink(string? url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
            uri.Scheme is "https" or "http")
            OpenUrl(uri.AbsoluteUri);
    }

    [DllImport("__Internal", EntryPoint = "SDL_OpenURL")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool OpenUrl([MarshalAs(UnmanagedType.LPUTF8Str)] string url);
}
