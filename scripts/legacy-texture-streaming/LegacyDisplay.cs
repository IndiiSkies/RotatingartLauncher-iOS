using System.Reflection;
using System.Runtime.InteropServices;
using RotatingArtLauncher;

namespace LegacyTextureStreaming;

public static class LegacyDisplay
{
    private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
    private static Type? main;
    private static MethodInfo? setDisplay;
    private static FieldInfo? screenWidth, screenHeight, modeCount, modeWidths, modeHeights, drawing;

    public static void PrepareOrientation()
    {
        // Compatibility entry point for previously prepared games. Leave SDL
        // orientation selection to the app's existing supported orientations.
    }

    // The desktop menus require 600 logical pixels vertically. FNA scales this
    // backbuffer to the smaller iOS drawable during presentation.
    public static (int Width, int Height) Fit(int width, int height)
    {
        return GameDisplaySize.FitLegacy(width, height);
    }

    public static void Update(object instance)
    {
        if (!OperatingSystem.IsIOS()) return;
        var window = GetKeyboardFocus();
        if (window == IntPtr.Zero || !GetWindowSize(window, out var w, out var h) || w <= 0 || h <= 0) return;
        if (main != instance.GetType())
        {
            main = instance.GetType();
            setDisplay = main.GetMethod("SetDisplayMode", Flags, [typeof(int), typeof(int), typeof(bool)]);
            screenWidth = main.GetField("screenWidth", Flags);
            screenHeight = main.GetField("screenHeight", Flags);
            modeCount = main.GetField("numDisplayModes", Flags);
            modeWidths = main.GetField("displayWidth", Flags);
            modeHeights = main.GetField("displayHeight", Flags);
            drawing = main.GetField("_isDrawingOrUpdating", Flags | BindingFlags.Instance);
        }
        var size = Fit(w, h);
        if (screenWidth is null || screenHeight is null || setDisplay is null) return;
        // A mobile surface has one output mode. Desktop enumeration may return
        // only portrait modes, all rejected by Terraria's desktop size limits.
        if (modeCount?.GetValue(null) is not 1 ||
            modeWidths?.GetValue(null) is not int[] widths || widths.Length != 1 || widths[0] != size.Width ||
            modeHeights?.GetValue(null) is not int[] heights || heights.Length != 1 || heights[0] != size.Height)
        {
            modeWidths?.SetValue(null, new[] { size.Width });
            modeHeights?.SetValue(null, new[] { size.Height });
            modeCount?.SetValue(null, 1);
        }
        if ((int)screenWidth.GetValue(null)! == size.Width && (int)screenHeight.GetValue(null)! == size.Height) return;
        // The host applies the same sizing policy between frames. DrawMenu
        // must not reset the graphics device while its SpriteBatch is active.
        if (drawing?.GetValue(instance) is true) return;
        main!.GetField("maxScreenW", Flags)?.SetValue(null, Math.Max(size.Width, 1920));
        main.GetField("maxScreenH", Flags)?.SetValue(null, Math.Max(size.Height, 1200));
        setDisplay.Invoke(null, [size.Width, size.Height, false]);
        Console.WriteLine($"RAL: Legacy drawable {w}x{h}, logical display {size.Width}x{size.Height}");
    }

    [DllImport("__Internal", EntryPoint = "SDL_GetKeyboardFocus")]
    private static extern IntPtr GetKeyboardFocus();
    [DllImport("__Internal", EntryPoint = "SDL_GetWindowSizeInPixels")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool GetWindowSize(IntPtr window, out int width, out int height);
}
