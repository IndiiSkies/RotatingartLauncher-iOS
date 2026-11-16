using Mono.Cecil;
using RotatingArtLauncher;

if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: PrepareTerrariaAot <Terraria.exe> <output directory>");
    return 1;
}

try
{
    var source = Path.GetFullPath(args[0]);
    var image = TerrariaCompatibility.PrepareExecutable(source)
        ?? throw new InvalidDataException("Terraria AOT requires the supported macOS Steam build of Terraria 1.4.5.6.");
    var output = Path.GetFullPath(args[1]);
    var sourceDirectory = Path.GetDirectoryName(source)!;
    Directory.CreateDirectory(output);
    using var resolver = new DefaultAssemblyResolver();
    resolver.AddSearchDirectory(sourceDirectory);
    resolver.AddSearchDirectory(output);
    var reader = new ReaderParameters { AssemblyResolver = resolver };
    using var game = AssemblyDefinition.ReadAssembly(new MemoryStream(image, writable: false), reader);
    var references = game.MainModule.AssemblyReferences.Select(reference => reference.Name).ToHashSet(StringComparer.Ordinal);
    EmbeddedResource? reLogic = null;
    foreach (var resource in game.MainModule.Resources.OfType<EmbeddedResource>())
    {
        const string prefix = "Terraria.Libraries.";
        if (!resource.Name.StartsWith(prefix, StringComparison.Ordinal) ||
            !resource.Name.EndsWith(".dll", StringComparison.Ordinal))
            continue;

        var name = references.FirstOrDefault(reference =>
            reference != "Newtonsoft.Json" && resource.Name.EndsWith("." + reference + ".dll", StringComparison.OrdinalIgnoreCase));
        if (name is null)
            continue;

        if (name == "ReLogic")
        {
            reLogic = resource;
            continue;
        }
        using var input = resource.GetResourceStream();
        using var file = File.Create(Path.Combine(output, name + ".dll"));
        input.CopyTo(file);
    }

    using var reLogicImage = reLogic?.GetResourceStream()
        ?? throw new InvalidDataException("The Terraria executable is missing ReLogic.");
    using var reLogicAssembly = AssemblyDefinition.ReadAssembly(reLogicImage, reader);
    WriteForIos(reLogicAssembly, Path.Combine(output, "ReLogic.dll"));
    using var fna = AssemblyDefinition.ReadAssembly(Path.Combine(sourceDirectory, "FNA.dll"), reader);
    var expectedFna = game.MainModule.AssemblyReferences.Single(reference => reference.Name == "FNA");
    if (fna.Name.FullName != expectedFna.FullName)
        throw new InvalidDataException($"Terraria requires {expectedFna.FullName}.");
    WriteForIos(fna, Path.Combine(output, "FNA.dll"));
    // The world-list reader throws WindowsBase's FileFormatException for
    // invalid headers. Mono AOT must resolve that constructor on iOS too.
    var getMetadata = game.MainModule.GetType("Terraria.IO.WorldFile").Methods
        .Single(method => method.Name == "GetAllMetadata");
    var invalidHeader = getMetadata.Body.Instructions.Single(instruction =>
        instruction.OpCode == Mono.Cecil.Cil.OpCodes.Newobj &&
        instruction.Operand is MethodReference constructor &&
        constructor.DeclaringType.FullName == "System.IO.FileFormatException");
    invalidHeader.Operand = game.MainModule.ImportReference(
        typeof(InvalidDataException).GetConstructor([typeof(string)])!);
    WriteForIos(game, Path.Combine(output, "Terraria.dll"));
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}

static void WriteForIos(AssemblyDefinition assembly, string destination)
{
    // Legacy desktop Code Access Security requests refer to APIs absent on .NET iOS.
    assembly.SecurityDeclarations.Clear();
    assembly.Write(destination, new WriterParameters { DeterministicMvid = true });
}
