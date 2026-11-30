namespace RotatingArtLauncher;

internal static class GameDisplaySize
{
    // Legacy's desktop menus need an 800x600 logical canvas. Preserve aspect
    // ratio in both orientations without restricting supported orientations.
    public static (int Width, int Height) FitLegacy(int width, int height)
    {
        if (width <= 0 || height <= 0) return (0, 0);
        var scale = Math.Max(1d, Math.Max(800d / width, 600d / height));
        return ((int)Math.Ceiling(width * scale), (int)Math.Ceiling(height * scale));
    }
}
