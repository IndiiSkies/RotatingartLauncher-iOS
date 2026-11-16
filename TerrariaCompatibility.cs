using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Security.Cryptography;

namespace RotatingArtLauncher;

internal static class TerrariaCompatibility
{
    // Terraria 1.4.5.6 for macOS, Steam build 22266454.
    private const string SupportedExecutableHash = "BB3BC934282F14C5FB53C1C97565784EACA29A6F97A692B984163A2CB5AB85BA";

    public static byte[]? PrepareExecutable(string path)
    {
        if (!Path.GetFileName(path).Equals("Terraria.exe", StringComparison.OrdinalIgnoreCase))
            return null;

        var image = File.ReadAllBytes(path);
        if (Convert.ToHexString(SHA256.HashData(image)) != SupportedExecutableHash)
            return null;

        // SocialAPI.Initialize defaults the client to Steam. Select its existing None mode.
        image[0x4F9325] = 0x16; // ldc.i4.0

        // Omit the desktop RGB peripheral setup, update and shutdown calls.
        image.AsSpan(0x367187, 5).Clear(); // Main.LoadContent
        image.AsSpan(0x37195E, 5).Clear(); // Main.DoUpdate
        image.AsSpan(0x371C00, 5).Clear(); // Main.DoUpdate
        image.AsSpan(0x3DA0A7, 5).Clear(); // Main.TryDisposingEverything

        // Use StartForceLoad's Quick Launch branch so it marks loading complete
        // without asking the interpreter to eagerly JIT all the game's methods.
        image[0x3543C4] = 0x17; // ldc.i4.1
        image.AsSpan(0x3543C5, 4).Clear(); // nop
        // Skip the desktop screenshot encoder in DrawTick. System.Drawing's
        // image codecs are unavailable in the iOS runtime.
        image.AsSpan(0x3FC55C, 10).Clear(); // nop (load capture manager and call DrawTick)

        // Use EndDraw's Mono branch. Its desktop frame-skip heuristic otherwise
        // requests full collections that pause iOS Mono's world-generation worker.
        image[0x3FC3AC] = 0x17; // ldc.i4.1 (skip the opportunistic generation-2 collections)
        return image;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Terraria is imported at runtime and is never trimmed.")]
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "The reflected type belongs to the imported executable.")]
    public static Action TrackDrawable(Assembly assembly)
    {
        var main = assembly.GetType("Terraria.Main", throwOnError: true)!;
        const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var setDisplayMode = main.GetMethod("SetDisplayMode", flags, [typeof(int), typeof(int), typeof(bool)])!
            .CreateDelegate<Action<int, int, bool>>();
        var maxWidth = main.GetField("maxScreenW", flags)!;
        var maxHeight = main.GetField("maxScreenH", flags)!;
        var minWidth = main.GetField("minScreenW", flags)!;
        var minHeight = main.GetField("minScreenH", flags)!;
        var currentWidth = main.GetField("screenWidth", flags)!;
        var currentHeight = main.GetField("screenHeight", flags)!;
        var loaded = main.GetField("_isAsyncLoadComplete", flags)!;
        (int Width, int Height) applied = default;
        return () =>
        {
            if (!SdlInput.DrawableSize(out var width, out var height) ||
                width <= 0 || height <= 0 || applied == (width, height) ||
                loaded.GetValue(null) is not true)
                return;

            applied = (width, height);
            maxWidth.SetValue(null, Math.Max(width, (int)maxWidth.GetValue(null)!));
            maxHeight.SetValue(null, Math.Max(height, (int)maxHeight.GetValue(null)!));
            minWidth.SetValue(null, Math.Min(width, (int)minWidth.GetValue(null)!));
            minHeight.SetValue(null, Math.Min(height, (int)minHeight.GetValue(null)!));
            setDisplayMode(width, height, false);
            Console.WriteLine($"RAL: drawable {width}x{height}, Terraria {(int)currentWidth.GetValue(null)!}x{(int)currentHeight.GetValue(null)!}");
        };
    }
}
