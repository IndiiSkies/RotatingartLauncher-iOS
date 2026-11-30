using System.Reflection;
using System.Runtime.Loader;
using LegacyDiagnostics;
static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
var context=new AssemblyLoadContext("probe-fixture",true);
context.Resolving+=(_,n)=>n.Name=="LegacyDiagnostics"?typeof(RenderTrace).Assembly:null;
var assembly=context.LoadFromAssemblyPath(Path.GetFullPath(args[0]));
var main=assembly.GetType("Terraria.Main",true)!;var instance=Activator.CreateInstance(main);
var previous=Console.Error;var errors=new StringWriter();Console.SetError(errors);
try{
 main.GetMethod("DoDraw")!.Invoke(instance,null);main.GetMethod("DoDraw")!.Invoke(instance,null);
 Check((int)main.GetField("Caught")!.GetValue(null)! ==6,"probe changed catch execution");
 Check((int)main.GetField("Finalized")!.GetValue(null)! ==2,"probe changed finally execution");
 var lighting=assembly.GetType("Terraria.Lighting",true)!;lighting.GetMethod("LightTiles")!.Invoke(null,null);
 Check((int)lighting.GetField("Caught")!.GetValue(null)! ==1,"probe changed lighting catch execution");
 var logger=assembly.GetType("Terraria.TimeLogger",true)!;logger.GetMethod("DrawException")!.Invoke(null,[new Exception("logger fixture")]);
 Check((int)logger.GetField("Seen")!.GetValue(null)! ==1,"probe replaced original logger");
 Check((int)assembly.GetType("Terraria.World.Generation.WorldGenerator",true)!.GetMethod("GenerateWorld")!.Invoke(null,null)! ==1,"probe changed generation pass");
}finally{Console.SetError(previous);}
var text=errors.ToString();
Check(text.Contains("RALDIAG FRAME")&&text.Contains("screen=800x600"),"missing frame snapshot");
Check(text.Contains("renderCount=42")&&!text.Contains("probe error"),"instance fields were not read from the game instance");
Check(text.Contains("player.tile=10,11")&&text.Contains("player.light=r:0.5,g:0.25,b:0.125"),"lighting samples did not use the player's tile and light-array origin");
Check(text.Contains("hidden background")&&text.Contains("hidden nested")&&text.Contains("hidden tiles"),"swallowed errors were not logged");
Check(text.Contains("hidden lighting"),"swallowed lighting errors were not logged");
Check(text.Contains("RALDIAG WORLDGEN Fixture terrain"),"missing generation pass snapshot");
Console.WriteLine("PASS: instrumented catches, nested finally, original logger and generation pass still execute; suppressed errors and frame state are visible");
