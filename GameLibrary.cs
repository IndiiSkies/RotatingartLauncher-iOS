using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using Foundation;

namespace RotatingArtLauncher;

internal sealed record GameEntry(string Title, string AssemblyPath)
{
    public bool UsesTerrariaDisplaySettings =>
        Path.GetFileName(AssemblyPath) == "Terraria.exe" || TModLoaderCompatibility.IsLauncherGame(AssemblyPath);
}

internal static class GameLibrary
{
    public static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Games");

    private static readonly Dictionary<string, string> Catalog = ReadCatalog();
    private static readonly string BundledRoot = Path.Combine(NSBundle.MainBundle.BundlePath, "BundledGames");
    private static readonly string[] BundledGameFolders = ["Terraria", "tModLoader", "tModLoader-1.3"];

    public static bool HasBundledGamesToInstall() => BundledGameFolders.Any(name =>
        Directory.Exists(Path.Combine(BundledRoot, name)) && !NSUserDefaults.StandardUserDefaults.BoolForKey(BundledInstallKey(name)));

    public static void InstallBundledGames()
    {
        Directory.CreateDirectory(Root);
        var defaults = NSUserDefaults.StandardUserDefaults;
        var staging = Path.Combine(Path.GetDirectoryName(Root)!, ".install-bundled-game");
        foreach (var name in BundledGameFolders)
        {
            var source = Path.Combine(BundledRoot, name);
            var key = BundledInstallKey(name);
            if (!Directory.Exists(source) || defaults.BoolForKey(key))
                continue;

            var destination = Path.Combine(Root, name);
            if (!Directory.Exists(destination) && !File.Exists(destination))
            {
                try
                {
                    if (Directory.Exists(staging))
                        Directory.Delete(staging, recursive: true);
                    CopyGameFolder(NSUrl.FromFilename(source), staging);
                }
                finally
                {
                    if (Directory.Exists(staging))
                        Directory.Delete(staging, recursive: true);
                }
            }
            defaults.SetBool(true, key);
        }
    }

    private static string BundledInstallKey(string name) => $"InstalledBundledGame.{name}";

    private static Dictionary<string, string> ReadCatalog()
    {
        using var stream = File.OpenRead(Path.Combine(NSBundle.MainBundle.BundlePath, "Assets", "games.json"));
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.EnumerateObject()
            .ToDictionary(item => item.Name, item => item.Value.GetString()!, StringComparer.OrdinalIgnoreCase);
    }

    public static IReadOnlyList<GameEntry> Read()
    {
        Directory.CreateDirectory(Root);
        var games = Directory.EnumerateDirectories(Root)
            .SelectMany(ReadEntries)
            .OrderBy(game => game.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(game => game.AssemblyPath, StringComparer.Ordinal)
            .ToArray();
        foreach (var game in games.Where(game => TModLoaderCompatibility.IsPrepared(game.AssemblyPath)))
            TModLoaderCompatibility.EnsureDataFolders(game.AssemblyPath);
        return games;
    }

    private static IEnumerable<GameEntry> ReadEntries(string folder)
    {
        var entries = Directory.EnumerateFiles(folder)
            .Where(IsManagedEntryPoint)
            .ToArray();
        var knownEntries = entries.Where(path => Catalog.ContainsKey(Path.GetFileName(path))).ToArray();
        return (knownEntries.Length > 0 ? knownEntries : entries)
            .Select(path => new GameEntry(
                Catalog.GetValueOrDefault(Path.GetFileName(path), Path.GetFileNameWithoutExtension(path)), path));
    }

    public static void Import(NSUrl url)
    {
        if (!url.StartAccessingSecurityScopedResource())
            throw new IOException("Files did not grant access to that folder.");

        var staging = Path.Combine(Path.GetDirectoryName(Root)!, $".import-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(Root);
            using var coordinator = new NSFileCoordinator();
            Exception? importError = null;
            coordinator.CoordinateRead(url, NSFileCoordinatorReadingOptions.WithoutChanges, out var error, source =>
            {
                try
                {
                    CopyGameFolder(source, staging);
                }
                catch (Exception failure)
                {
                    importError = failure;
                }
            });
            if (importError is not null)
                throw new IOException(importError.Message, importError);
            if (error is not null)
                throw new IOException(error.LocalizedDescription);
        }
        finally
        {
            url.StopAccessingSecurityScopedResource();
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    private static void CopyGameFolder(NSUrl source, string staging)
    {
        var sourcePath = source.Path ?? throw new IOException("Files returned no folder path.");
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(sourcePath));
        if (name is "" or "." or "..")
            throw new IOException("Choose a game folder.");

        var destination = Path.Combine(Root, name);
        if (Directory.Exists(destination) || File.Exists(destination))
            throw new IOException($"A folder named “{name}” already exists in Games.");

        if (!NSFileManager.DefaultManager.Copy(source, NSUrl.FromFilename(staging), out var copyError))
            throw new IOException(copyError!.LocalizedDescription);
        if (!ReadEntries(staging).Any())
            throw new IOException("Choose the folder containing the game's managed .dll or .exe.");

        Directory.Move(staging, destination);
    }

    public static void ImportMod(NSUrl url, string assembly)
    {
        var name = url.LastPathComponent ?? "";
        if (name != Path.GetFileName(name) || !Path.GetExtension(name).Equals(".tmod", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose a .tmod file.");
        if (!url.StartAccessingSecurityScopedResource())
            throw new IOException("Files did not grant access to that mod.");

        var mods = Path.Combine(TModLoaderCompatibility.SaveDirectory(assembly), "Mods");
        var temporary = Path.Combine(mods, $".import-{Guid.NewGuid():N}");
        try
        {
            TModLoaderCompatibility.EnsureDataFolders(assembly);
            var destination = Path.Combine(mods, name);
            if (File.Exists(destination))
                throw new IOException("A mod with that filename already exists. Replace it in Files to update it.");

            using var coordinator = new NSFileCoordinator();
            string? failure = null;
            coordinator.CoordinateRead(url, NSFileCoordinatorReadingOptions.WithoutChanges, out var error, source =>
            {
                if (!NSFileManager.DefaultManager.Copy(source, NSUrl.FromFilename(temporary), out var copyError))
                    failure = copyError!.LocalizedDescription;
            });
            if (failure is not null || error is not null)
                throw new IOException(failure ?? error!.LocalizedDescription);

            using (var stream = File.OpenRead(temporary))
            {
                Span<byte> header = stackalloc byte[4];
                if (stream.ReadAtLeast(header, header.Length, false) != header.Length ||
                    !header.SequenceEqual("TMOD"u8))
                    throw new IOException("The file does not have a valid tModLoader header.");
            }
            File.Move(temporary, destination);
        }
        finally
        {
            url.StopAccessingSecurityScopedResource();
            File.Delete(temporary);
        }
    }

    private static bool IsManagedEntryPoint(string path)
    {
        if (!Path.GetExtension(path).Equals(".dll", StringComparison.OrdinalIgnoreCase) &&
            !Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase))
            return false;

        try
        {
            using var reader = new PEReader(File.OpenRead(path));
            var header = reader.PEHeaders.CorHeader;
            return header is not null && reader.HasMetadata &&
                reader.GetMetadataReader().IsAssembly &&
                header.Flags.HasFlag(CorFlags.ILOnly) &&
                !header.Flags.HasFlag(CorFlags.NativeEntryPoint) &&
                (header.EntryPointTokenOrRelativeVirtualAddress & unchecked((int)0xff000000)) == 0x06000000;
        }
        catch (BadImageFormatException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }
}
