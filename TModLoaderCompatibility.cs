using System.Security.Cryptography;

namespace RotatingArtLauncher;

internal static class TModLoaderCompatibility
{
    public const string Profile = "tModLoader-2026.03.3.0-ios-v1";
    public const string ProfileFile = ".ral-tmodloader";
    public const string TerrariaHash = "BB3BC934282F14C5FB53C1C97565784EACA29A6F97A692B984163A2CB5AB85BA";

    public static string SaveDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "tModLoader");

    public static string ModsDirectory => Path.Combine(SaveDirectory, "Mods");

    public static bool IsPrepared(string assembly)
    {
        if (!Path.GetFileName(assembly).Equals("tModLoader.dll", StringComparison.OrdinalIgnoreCase))
            return false;
        var profile = Path.Combine(Path.GetDirectoryName(assembly)!, ProfileFile);
        return File.Exists(profile) && File.ReadAllText(profile).Trim() == Profile;
    }

    public static void EnsureDataFolders()
    {
        foreach (var folder in new[] { "Mods", "Players", "Worlds", "ModConfigs", "ResourcePacks" })
            Directory.CreateDirectory(Path.Combine(SaveDirectory, folder));
    }

    public static bool Validate(string assembly)
    {
        if (!Path.GetFileName(assembly).Equals("tModLoader.dll", StringComparison.OrdinalIgnoreCase))
            return false;

        var folder = Path.GetDirectoryName(assembly)!;
        if (!IsPrepared(assembly))
            throw new InvalidOperationException("Prepare this tModLoader installation with the launcher’s iOS preparation tool.");

        var vanilla = Path.GetFullPath(Path.Combine(folder, "..", "Terraria"));
        if (!IsSupportedTerraria(Path.Combine(vanilla, "Terraria.exe")) ||
            !Directory.Exists(Path.Combine(vanilla, "Content")))
        {
            throw new InvalidOperationException(
                "Import the supported Steam Terraria resources in a folder named Terraria alongside tModLoader.");
        }

        EnsureDataFolders();
        return true;
    }

    public static bool IsSupportedTerraria(string path)
    {
        if (!File.Exists(path))
            return false;
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)) == TerrariaHash;
    }
}
