using System.Reflection;
using LegacyTextureStreaming;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
static ContentReader Input(string asset="Images/Tile_1", int prefix=0)
{
 var stream=new MemoryStream();using(var writer=new BinaryWriter(stream,System.Text.Encoding.UTF8,true)){
 writer.Write(new byte[prefix]);writer.Write(0);writer.Write(16);writer.Write(8);writer.Write(2);
 writer.Write(512);writer.Write(new byte[512]);writer.Write(128);writer.Write(new byte[128]);writer.Write(123456);
 }stream.Position=prefix;return new ContentReader(stream,asset);
}
var core=typeof(VanillaTextures<Texture2D>).GetMethod("TryReadCore",BindingFlags.NonPublic|BindingFlags.Static)!;
Texture2D? Read(ContentReader r)=> (Texture2D?)core.Invoke(null,[r,null]);
using(var r=Input()){
 var texture=Read(r)!;Check(texture.Width==16&&texture.Height==8,"dimensions lost");
 Check(r.ContentManager.Reads==0,"pixels loaded eagerly");Check(r.ReadInt32()==123456,"mip skip corrupted following content");
 texture.Upload!();Check(r.ContentManager.Reads==1,"texture did not load on first use");
 Check(texture.Adopted&&texture.LevelCount==2&&texture.Format==7,"handle or metadata not adopted");
 Check(r.ContentManager.Source!.IsDisposed,"temporary source leaked");Check(!texture.IsDisposed,"placeholder disposed");
 Check(r.ContentManager.Recorded==0,"temporary source retained in content manager");
}
foreach(var asset in new[]{"Images/Background_87", "images\\background_63"})
using(var r=Input(asset)){Check(Read(r)==null&&r.BaseStream.Position==0,"background must use the normal reader without consuming its payload");}
using(var r=Input("Models/Embedded")){Check(Read(r)==null&&r.BaseStream.Position==0,"embedded font texture deferred incorrectly");}
using(var r=Input()){r.version=4;Check(Read(r)==null&&r.BaseStream.Position==0,"legacy XNB consumed before fallback");}
using(var r=Input("Fonts/Mouse_Text",20)){
 var texture=Read(r)!;Check(r.ContentManager.Reads==0,"font page loaded eagerly");texture.Upload!();
 Check(r.ContentManager.PageReads==1&&r.ContentManager.Reads==0,"font materialization loaded entire font");
 Check(texture.Adopted&&!texture.IsDisposed,"font page adoption failed");
 Check(texture.AdoptedWidth==16&&texture.AdoptedHeight==8,"embedded page offset lost");
}
Console.WriteLine("PASS: lazy upload, mip skipping, ownership, metadata, and embedded-texture fallback");
namespace Microsoft.Xna.Framework.Graphics{
 public class GraphicsDevice{}
 public class Texture2D:IDisposable{
  public int Width{get;}public int Height{get;}public int Format{get;protected set;}public int LevelCount{get;protected set;}=1;
  public Action? Upload;public int AdoptedWidth,AdoptedHeight;public bool Adopted;public bool IsDisposed{get;private set;}
  public Texture2D(GraphicsDevice d,int w,int h,Action? upload){Width=w;Height=h;Upload=upload;}
  public void AdoptDeferredTexture(Texture2D source){Adopted=true;AdoptedWidth=source.Width;AdoptedHeight=source.Height;Upload=null;}
  public void Dispose()=>IsDisposed=true;
  public void SourceMetadata(){Format=7;LevelCount=2;}
 }
}
namespace Microsoft.Xna.Framework.Content{
 public class ContentReader:BinaryReader{
  internal ContentManager? Owner;internal int version=5;public string AssetName{get;}public ContentManager ContentManager{get;}=new();
  public ContentReader(Stream s,string asset):base(s){AssetName=asset;ContentManager.Payload=((MemoryStream)s).ToArray();}
 }
 public class Texture2DReader{
  protected internal Texture2D Read(ContentReader reader,Texture2D? existing){
   reader.ReadInt32();var w=reader.ReadInt32();var h=reader.ReadInt32();reader.Owner!.PageReads++;
   var t=new Texture2D(new(),w,h,null);t.SourceMetadata();return t;
  }
 }
 public class ContentManager{
  public int Reads,Recorded,PageReads;public Texture2D? Source;public byte[] Payload=[];
  protected Stream OpenStream(string asset){var s=new MemoryStream();s.Write("XNBw"u8);s.Write(Payload);s.Position=0;return s;}
  private ContentReader GetContentReaderFromXnb(string asset,ref Stream stream,BinaryReader input,char platform,Action<IDisposable>? record){return new ContentReader(new MemoryStream(Payload),asset){Owner=this};}
  internal GraphicsDevice GetGraphicsDevice()=>new();
  protected T ReadAsset<T>(string name,Action<IDisposable> record){Reads++;Source=new Texture2D(new(),16,8,null);Source.SourceMetadata();record(Source);return (T)(object)Source;}
 }
}
