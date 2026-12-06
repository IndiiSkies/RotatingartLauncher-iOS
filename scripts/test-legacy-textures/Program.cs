using LegacyTextureStreaming;
using Mono.Cecil;
using Microsoft.Xna.Framework.Graphics;
static void Check(bool ok,string error){if(!ok)throw new Exception(error);}
static MemoryStream Header(int version=1){var s=new MemoryStream();using(var w=new BinaryWriter(s,System.Text.Encoding.UTF8,true)){w.Write(version);w.Write(32);w.Write(32);}s.Position=0;return s;}
static void Register<T>(MemoryStream input) where T:class,IDisposable=>DeferredRawTextures<T>.Register(new Dictionary<string,T>(),"Gores/Test.rawimg",new GraphicsDevice(),()=>input,(_,_)=>throw new Exception("Unexpected pixel read"),f=>Task.FromResult(f()));
var missing=Header();try{Register<OldTexture>(missing);throw new Exception("Expected incompatible FNA error");}catch(InvalidOperationException e){Check(e.Message.Contains("FNA.dll"),"missing API not explained");}Check(!missing.CanRead,"failed registration leaked the archive entry");
var corrupt=Header(99);try{Register<Texture2D>(corrupt);throw new Exception("Expected invalid header");}catch(InvalidDataException){}Check(!corrupt.CanRead,"invalid header leaked the archive entry");
using(var success=Header()){Register<Texture2D>(success);Check(success.CanRead,"successful registration stole the caller-owned stream");}
UploadTests.Run();
foreach(var path in args){using var fna=ModuleDefinition.ReadModule(path);var texture=fna.GetType("Microsoft.Xna.Framework.Graphics.Texture2D");var parent=fna.GetType("Microsoft.Xna.Framework.Graphics.Texture");Check(texture.Methods.Any(m=>m.IsConstructor&&m.Parameters.Count==4&&m.Parameters[3].ParameterType.FullName=="System.Action"),"FNA missing deferred constructor: "+path);Check(parent.Methods.Any(m=>m.Name=="AdoptDeferredTexture"),"FNA missing handle adoption: "+path);}
Console.WriteLine("PASS: deferred-texture API contract, failure cleanup, and successful stream ownership.");
namespace Microsoft.Xna.Framework.Graphics
{
 public class GraphicsDevice{}
 public class OldTexture:IDisposable{public string? Name{get;set;}public bool IsDisposed=>false;public void Dispose(){}}
 public class Texture2D:OldTexture{public Texture2D(GraphicsDevice d,int width,int height,Action upload){}public void AdoptDeferredTexture(Texture2D texture){}}
}
