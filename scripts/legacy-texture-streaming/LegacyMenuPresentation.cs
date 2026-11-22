using System.Reflection;

namespace LegacyTextureStreaming;

// Optional, user-provided menu files stay outside the app and mod archives.
public static class LegacyMenuPresentation
{
    private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static Type? mainType;
    private static MethodInfo? getMod;
    private static object? originalLogo, originalLogo2, logo, background;
    private static object? musicOwner;
    private static int musicSlot = 6;
    private static bool attemptedAssets, loggedError;

    private static object? Mod(object main, string name)
    {
        if (mainType != main.GetType())
        {
            mainType = main.GetType();
            getMod = mainType.Assembly.GetType("Terraria.ModLoader.ModLoader")?.GetMethod("GetMod", Flags, [typeof(string)]);
        }
        return getMod?.Invoke(null, [name]);
    }

    public static int SelectMusic(int current, object main)
    {
        if (current != 6 || !Enabled() || main.GetType().GetField("gameMenu", Flags)?.GetValue(null) is not true)
            return current;
        try
        {
            if (Mod(main, "CalamityMod") is null) return current;
            var mod = Mod(main, "CalamityModMusic");
            if (mod is null) { musicOwner = null; return current; }
            if (!ReferenceEquals(mod, musicOwner))
            {
                var getSlot = mod.GetType().GetMethods(Flags).Single(m => m.Name == "GetSoundSlot" &&
                    m.GetParameters() is var p && p.Length == 2 && p[1].ParameterType == typeof(string));
                var soundType = Enum.ToObject(getSlot.GetParameters()[0].ParameterType, 51);
                musicSlot = (int)getSlot.Invoke(mod, [soundType, "Sounds/Music/Calamity"])!;
                if (musicSlot <= 0) return current; // Resources may still be loading.
                musicOwner = mod;
                Console.WriteLine($"RAL: Calamity title music slot {musicSlot} (managed menu compatibility)");
            }
            return musicSlot > 0 ? musicSlot : current;
        }
        catch (Exception e) { Report(e); return current; }
    }

    public static void DrawBackground(object main)
    {
        try
        {
            var type = main.GetType();
            if (!Enabled() || Mod(main, "CalamityMod") is null)
            {
                if (originalLogo is not null)
                {
                    type.GetField("logoTexture", Flags)!.SetValue(null, originalLogo);
                    type.GetField("logo2Texture", Flags)!.SetValue(null, originalLogo2);
                }
                return;
            }
            if (!attemptedAssets)
            {
                attemptedAssets = true;
                var device = type.GetProperty("GraphicsDevice", Flags)!.GetValue(main)!;
                var textureType = type.GetField("logoTexture", Flags)!.FieldType;
                var fromStream = textureType.GetMethods(Flags).Single(m => m.Name == "FromStream" && m.GetParameters().Length == 2);
                object Load(string file)
                {
                    using var stream = File.OpenRead(Path.Combine(AssetDirectory, file));
                    return fromStream.Invoke(null, [device, stream])!;
                }
                // Finish loading both before changing any vanilla state.
                logo = Load("Logo.png"); background = Load("ClassicMenuBackground.png");
                originalLogo = type.GetField("logoTexture", Flags)!.GetValue(null);
                originalLogo2 = type.GetField("logo2Texture", Flags)!.GetValue(null);
                Console.WriteLine("RAL: loaded optional Calamity menu artwork");
            }
            if (logo is null || background is null) return;
            type.GetField("logoTexture", Flags)!.SetValue(null, logo);
            type.GetField("logo2Texture", Flags)!.SetValue(null, logo);
            var width = (int)type.GetField("screenWidth", Flags)!.GetValue(null)!;
            var height = (int)type.GetField("screenHeight", Flags)!.GetValue(null)!;
            var textureWidth = (int)logo.GetType().GetProperty("Width")!.GetValue(logo)!;
            type.GetField("logoRotation", Flags)!.SetValue(main, 0f);
            type.GetField("logoScale", Flags)!.SetValue(main, Math.Min(1f, width * .72f / textureWidth));
            var batch = type.GetField("spriteBatch", Flags)!.GetValue(null)!;
            var draw = batch.GetType().GetMethods().Single(m => m.Name == "Draw" && m.GetParameters() is var p &&
                p.Length == 3 && p[1].ParameterType.FullName == "Microsoft.Xna.Framework.Rectangle");
            var parameters = draw.GetParameters();
            var backgroundWidth = (int)background.GetType().GetProperty("Width")!.GetValue(background)!;
            var backgroundHeight = (int)background.GetType().GetProperty("Height")!.GetValue(background)!;
            var scale = Math.Max((double)width / backgroundWidth, (double)height / backgroundHeight);
            var w = (int)Math.Ceiling(backgroundWidth * scale); var h = (int)Math.Ceiling(backgroundHeight * scale);
            var destination = Activator.CreateInstance(parameters[1].ParameterType, [(width-w)/2, (height-h)/2, w, h]);
            var white = parameters[2].ParameterType.GetProperty("White", BindingFlags.Static | BindingFlags.Public)!.GetValue(null);
            draw.Invoke(batch, [background, destination, white]);
        }
        catch (Exception e) { Report(e); }
    }

    private static string AssetDirectory => Path.Combine(Directory.GetCurrentDirectory(), "MenuAssets", "Calamity");
    private static bool Enabled() => File.Exists(Path.Combine(AssetDirectory, "enabled"));
    private static void Report(Exception e)
    {
        if (loggedError) return;
        loggedError = true;
        Console.WriteLine("RAL: optional Calamity menu fallback: " + (e.InnerException ?? e).Message);
    }
}
