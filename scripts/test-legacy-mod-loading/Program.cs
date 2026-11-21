using System.Reflection;
using System.Runtime.Loader;
using LegacyTextureStreaming;

var directory = Path.Combine(AppContext.BaseDirectory, "fixtures");
// Deliberately preload identical assembly names into Default. A mod must use
// the running game's types even when Default can satisfy its assembly reference.
var defaultJson = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(directory, "Newtonsoft.Json.dll"));
var defaultFna = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(directory, "FNA.dll"));
var defaultGame = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(directory, "Terraria.dll"));
var owner = new GameContext(directory);
var game = owner.LoadFromAssemblyPath(Path.Combine(directory, "Terraria.dll"));
var json = owner.LoadFromAssemblyPath(Path.Combine(directory, "Newtonsoft.Json.dll"));
var fna = owner.LoadFromAssemblyPath(Path.Combine(directory, "FNA.dll"));
var baseType = game.GetType("Terraria.ModLoader.Mod", throwOnError: true)!;
var jsonType = json.GetType("Newtonsoft.Json.JsonSerializerSettings", throwOnError: true)!;
if (baseType == defaultGame.GetType(baseType.FullName!)) throw new Exception("Fixture did not isolate game types.");

// Model tModLoader's assembly-resolve table for a library loaded from a mod.
var libraryContext = new AssemblyLoadContext("mod-dependency");
using var libraryStream = File.OpenRead(Path.Combine(directory, "LegacyRegressionDependency.dll"));
var library = libraryContext.LoadFromStream(libraryStream);
ResolveEventHandler resolver = (_, args) => new AssemblyName(args.Name).Name == "LegacyRegressionDependency" ? library : null;
AppDomain.CurrentDomain.AssemblyResolve += resolver;
using var reflection = owner.EnterContextualReflection();
try
{
    var image = File.ReadAllBytes(Path.Combine(directory, "LegacyRegressionMod.dll"));
    var first = LegacyModAssemblyLoader.Load(image, null, jsonType);
    var second = LegacyModAssemblyLoader.Load(image, null, jsonType);
    foreach (var assembly in new[] { first, second })
    {
        var mod = assembly.GetTypes().SingleOrDefault(t => t.IsSubclassOf(baseType));
        if (mod is null) throw new Exception("Reproduced Legacy error: mod does not have a class extending Mod (assembly/type identity mismatch).");
        if (mod.GetProperty("Json")!.PropertyType != jsonType) throw new Exception("Mod used the host JSON copy.");
        if (mod.GetProperty("Vector")!.PropertyType != fna.GetType("Microsoft.Xna.Framework.Vector2")) throw new Exception("Mod used the host FNA copy.");
        if (mod.GetProperty("Dependency")!.PropertyType.Assembly != library) throw new Exception("Mod dependency resolution no longer works.");
        var instance = Activator.CreateInstance(mod)!;
        if (mod.GetProperty("HostValue")!.GetValue(instance)!.GetType() != typeof(object)) throw new Exception("Host framework identity was not shared.");
    }
    if (first == second || AssemblyLoadContext.GetLoadContext(first) == AssemblyLoadContext.GetLoadContext(second))
        throw new Exception("Separate mod loads lost their isolation.");
    Console.WriteLine("PASS: Mod discovery, game/FNA/JSON identity, mod dependency fallback, framework identity and reload isolation.");
}
finally { AppDomain.CurrentDomain.AssemblyResolve -= resolver; }

sealed class GameContext(string directory) : AssemblyLoadContext
{
    protected override Assembly? Load(AssemblyName name) => name.Name is "Terraria" or "FNA" or "Newtonsoft.Json"
        ? LoadFromAssemblyPath(Path.Combine(directory, name.Name + ".dll")) : null;
}
