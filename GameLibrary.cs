using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using Foundation;

namespace RotatingArtLauncher;

internal sealed record GameEntry(string Title, string AssemblyPath)
{
    public bool UsesTerrariaDisplaySettings =>
        Path.GetFileName(AssemblyPath) is "Terraria.exe" or "tModLoader.dll";
}

internal static class GameLibrary
{
    public static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Games");

    private static readonly Dictionary<string, string> Catalog = ReadCatalog();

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
        return Directory.EnumerateDirectories(Root)
            .SelectMany(ReadEntries)
            .OrderBy(game => game.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(game => game.AssemblyPath, StringComparer.Ordinal)
            .ToArray();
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
