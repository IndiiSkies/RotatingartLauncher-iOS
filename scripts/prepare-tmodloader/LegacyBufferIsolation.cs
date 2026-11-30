using LegacyDiagnostics;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static partial class DesktopPatches
{
    public static void PrepareLegacyBufferIsolation(string source,string dependencies,string output)
    {
        if(File.Exists(output))throw new IOException("Use a new output file.");
        using var resolver=new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(source))!);
        resolver.AddSearchDirectory(Path.GetFullPath(dependencies));
        using var game=AssemblyDefinition.ReadAssembly(source,new ReaderParameters{AssemblyResolver=resolver});
        var tile=game.MainModule.GetType("Terraria.Graphics.TileBatch");
        var upload=game.MainModule.ImportReference(typeof(IsolatedTileBuffers).GetMethod(nameof(IsolatedTileBuffers.Upload))!);
        var count=0;
        foreach(var method in tile.Methods.Where(m=>m.HasBody && new[]{"DrawBatch","SortedDrawBatch","SortAndApplyIndexData"}.Contains(m.Name)))
        foreach(var call in method.Body.Instructions.Where(i=>i.Operand is GenericInstanceMethod m && m.Name=="SetData" && m.Parameters.Count==3))
        {
            call.OpCode=OpCodes.Call;call.Operand=upload;count++;
        }
        if(count!=3)throw new InvalidDataException("Expected three tile uploads, found "+count);
        Write(game,output);
        Console.WriteLine("Prepared temporary isolation of all three tile vertex/index uploads; original runtime archive unchanged.");
    }
}
