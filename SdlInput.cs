using System.Runtime.InteropServices;

namespace RotatingArtLauncher;

internal static class SdlInput
{
    [DllImport("__Internal", EntryPoint = "RAL_NativeScreenScale")]
    internal static extern double NativeScreenScale();

    [DllImport("__Internal", EntryPoint = "RAL_HDRPotentialHeadroom")]
    internal static extern double HdrPotentialHeadroom();

    [DllImport("__Internal", EntryPoint = "RAL_AutomaticRenderPercent")]
    internal static extern int AutomaticRenderPercent([MarshalAs(UnmanagedType.I1)] bool metal);

    [DllImport("__Internal", EntryPoint = "RAL_MetalAvailable")]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool MetalAvailable();

    [DllImport("__Internal", EntryPoint = "RAL_GameWindow")]
    internal static extern IntPtr GameWindow();

    [DllImport("__Internal", EntryPoint = "RAL_FrameSerial")]
    internal static extern uint FrameSerial();

    [DllImport("__Internal", EntryPoint = "RAL_ObserveDesktopInput")]
    internal static extern void ObserveDesktopInput([MarshalAs(UnmanagedType.I1)] bool enabled);

    [DllImport("__Internal", EntryPoint = "RAL_DesktopInputSerial")]
    internal static extern uint DesktopInputSerial();

    [DllImport("__Internal", EntryPoint = "RAL_DrawableSize")]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool DrawableSize(out int width, out int height);

    [DllImport("__Internal", EntryPoint = "RAL_SetTextInput")]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool SetTextInput([MarshalAs(UnmanagedType.I1)] bool enabled);

    [DllImport("__Internal", EntryPoint = "RAL_SendBinding")]
    internal static extern void Send(int binding, [MarshalAs(UnmanagedType.I1)] bool down);

    [DllImport("__Internal", EntryPoint = "RAL_MovePointer")]
    internal static extern void MovePointer(float x, float y, [MarshalAs(UnmanagedType.I1)] bool relative);

    [DllImport("__Internal", EntryPoint = "SDL_GetScancodeFromName")]
    private static extern int GetScancode([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    public static int Parse(string name) => name.Trim().ToUpperInvariant() switch
    {
        "" => 0,
        "MOUSE LEFT" => -1,
        "MOUSE MIDDLE" => -2,
        "MOUSE RIGHT" => -3,
        _ => GetScancode(name.Trim())
    };
}
