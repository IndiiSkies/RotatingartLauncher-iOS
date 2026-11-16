using System.Security.Cryptography;

namespace RotatingArtLauncher;

internal static class TModLoaderCompatibility
{
    public const string Profile = "tModLoader-2026.03.3.0-ios-v1";
    public const string LegacyProfile = "tModLoader-0.11.8.11-ios-v1";
    public const string LegacyExecutable = "tModLoader.Legacy.exe";
    public const string ProfileFile = ".ral-tmodloader";
    public const string TerrariaHash = "BB3BC934282F14C5FB53C1C97565784EACA29A6F97A692B984163A2CB5AB85BA";

    public static bool IsLegacy(string assembly) =>
        Path.GetFileName(assembly).Equals(LegacyExecutable, StringComparison.OrdinalIgnoreCase);

    public static bool IsLauncherGame(string assembly) => IsLegacy(assembly) ||
        Path.GetFileName(assembly).Equals("tModLoader.dll", StringComparison.OrdinalIgnoreCase);

    public static string SaveDirectory(string assembly) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), IsLegacy(assembly) ? "tModLoader-1.3" : "tModLoader");

    public static bool IsPrepared(string assembly)
    {
        if (!IsLauncherGame(assembly))
            return false;
        var profile = Path.Combine(Path.GetDirectoryName(assembly)!, ProfileFile);
        return File.Exists(profile) && File.ReadAllText(profile).Trim() == (IsLegacy(assembly) ? LegacyProfile : Profile);
    }

    public static void EnsureDataFolders(string assembly)
    {
        string[] folders = IsLegacy(assembly)
            ? ["Mods", "Players", "Worlds", "Mod Configs", "Mod Sources", "TexturePacks"]
            : ["Mods", "Players", "Worlds", "ModConfigs", "ResourcePacks"];
        foreach (var folder in folders)
            Directory.CreateDirectory(Path.Combine(SaveDirectory(assembly), folder));
    }

    public static bool Validate(string assembly)
    {
        if (!IsLauncherGame(assembly))
            return false;

        var folder = Path.GetDirectoryName(assembly)!;
        if (!IsPrepared(assembly))
            throw new InvalidOperationException("Prepare this tModLoader installation with the launcher’s iOS preparation tool.");

        var vanilla = Path.GetFullPath(Path.Combine(folder, "..", "Terraria"));
        if (!IsLegacy(assembly) && (!IsSupportedTerraria(Path.Combine(vanilla, "Terraria.exe")) ||
            !Directory.Exists(Path.Combine(vanilla, "Content"))))
        {
            throw new InvalidOperationException(
                "Import the supported Steam Terraria resources in a folder named Terraria alongside tModLoader.");
        }

        if (IsLegacy(assembly) && !Directory.Exists(Path.Combine(folder, "Content")))
            throw new InvalidOperationException("The prepared 1.3-Legacy game folder is missing its Content folder.");
        EnsureDataFolders(assembly);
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
