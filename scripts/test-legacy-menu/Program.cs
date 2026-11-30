using LegacyTextureStreaming;
using Microsoft.Xna.Framework.Graphics;
Check(LegacyDisplay.Fit(896,414)==(1299,600),"XR display must fit desktop menu height");
Check(LegacyDisplay.Fit(1792,828)==(1792,828),"native landscape must remain unchanged");
Check(LegacyDisplay.Fit(0,414)==(0,0),"transient zero-sized drawable must be ignored");
Check(LegacyDisplay.Fit(640,480)==(800,600),"small drawable must preserve aspect ratio");
Check(LegacyDisplay.Fit(414,896)==(800,1732),"portrait display must preserve orientation and aspect ratio");
Check(LegacyDisplay.Fit(1024,768)==(1024,768),"iPad display must remain unchanged");
foreach(var size in new[]{(1266,585),(585,1266),(1266,585),(585,1266)})
{
 var fitted=LegacyDisplay.Fit(size.Item1,size.Item2);
 Check(fitted.Width>=800&&fitted.Height>=600,"rotation violated desktop minimum dimensions");
 Check(Math.Abs((double)fitted.Width/fitted.Height-(double)size.Item1/size.Item2)<.002,"rotation distorted aspect ratio");
 Check(LegacyDisplay.Fit(fitted.Width,fitted.Height)==fitted,"menu and game sizing must agree on an already fitted canvas");
}
var previous=Directory.GetCurrentDirectory();var temp=Path.Combine(Path.GetTempPath(),"ral-menu-test-"+Guid.NewGuid());
Directory.CreateDirectory(Path.Combine(temp,"MenuAssets","Calamity"));Directory.SetCurrentDirectory(temp);
try
{
 var main=new Terraria.Main();var original=Terraria.Main.logoTexture;
 Check(LegacyMenuPresentation.SelectMusic(6,main)==6,"disabled menu changed music");
 File.WriteAllText("MenuAssets/Calamity/enabled","");File.WriteAllBytes("MenuAssets/Calamity/Logo.png",[1]);File.WriteAllBytes("MenuAssets/Calamity/ClassicMenuBackground.png",[1]);
 Check(LegacyMenuPresentation.SelectMusic(6,main)==6,"track selected before array resize");
 Terraria.Main.music=new object?[200];Terraria.Main.musicFade=new float[100];
 Check(LegacyMenuPresentation.SelectMusic(6,main)==6,"track selected before fade array resize");
 Terraria.Main.musicFade=new float[200];
 Check(LegacyMenuPresentation.SelectMusic(6,main)==6,"track selected before track population");
 Terraria.Main.music[123]=new object();
 Check(LegacyMenuPresentation.SelectMusic(6,main)==123,"title music slot not selected");
 Check(LegacyMenuPresentation.SelectMusic(9,main)==9,"other music replaced");
 Terraria.Main.gameMenu=false;Check(LegacyMenuPresentation.SelectMusic(6,main)==6,"in-world music replaced");Terraria.Main.gameMenu=true;
 LegacyMenuPresentation.DrawBackground(main);Check(Terraria.Main.spriteBatch.Draws==1,"menu background not drawn");Check(Terraria.Main.logoTexture!=original,"menu logo not replaced");
 Check(Terraria.Main.logoTexture==Terraria.Main.logo2Texture,"logo layers differ");
 Terraria.ModLoader.ModLoader.CalamityLoaded=false;LegacyMenuPresentation.DrawBackground(main);Check(Terraria.Main.logoTexture==original,"vanilla logo not restored after disabling mod");Check(LegacyMenuPresentation.SelectMusic(6,main)==6,"disabled mod still plays title music");
 Console.WriteLine("PASS: optional menu, title music, gameplay isolation, artwork and mod-unload restoration");
}
finally{Directory.SetCurrentDirectory(previous);Directory.Delete(temp,true);}
static void Check(bool condition,string error){if(!condition)throw new Exception(error);}
namespace Terraria
{
 public class Main
 {
  public static object?[] music=new object?[50];public static float[] musicFade=new float[50];
  public static bool gameMenu=true;public static int screenWidth=800,screenHeight=400;
  public static Texture2D logoTexture=new(),logo2Texture=new();public static SpriteBatch spriteBatch=new();
  public float logoRotation,logoScale;public object GraphicsDevice=>this;
 }
}
namespace Terraria.ModLoader
{
 public enum SoundType{Music=51}
 public class Mod{public int GetSoundSlot(SoundType type,string name)=>type==SoundType.Music&&name=="Sounds/Music/Calamity"?123:throw new Exception("wrong music asset");}
 public static class ModLoader
 {
  public static bool CalamityLoaded=true;private static readonly Mod Music=new();
  public static Mod? GetMod(string name)=>CalamityLoaded?Music:null;
 }
}
namespace Microsoft.Xna.Framework
{
 public readonly record struct Rectangle(int X,int Y,int Width,int Height);
 public readonly struct Color{public static Color White=>new();}
}
namespace Microsoft.Xna.Framework.Graphics
{
 public class Texture2D
 {
  public int Width=>1024;public int Height=>256;
  public static Texture2D FromStream(object device,Stream stream)=>new();
 }
 public class SpriteBatch
 {
  public int Draws;public void Draw(Texture2D texture,Microsoft.Xna.Framework.Rectangle destination,Microsoft.Xna.Framework.Color color){if(destination.Width<800||destination.Height<400)throw new Exception("background doesn't cover screen");Draws++;}
 }
}
