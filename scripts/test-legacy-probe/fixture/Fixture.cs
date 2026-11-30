namespace Terraria {
 public sealed class Main {
  public static int Caught, Finalized;
  public static int screenWidth=800,screenHeight=600;
  public static int myPlayer;
  public static Player[] player=[new()];
  public int renderCount=42;
  public void DoDraw(){RenderBackground();OldDrawBackground();RenderTiles();}
  public void DrawInterface(){}
  public void RenderBackground(){try{throw new InvalidOperationException("hidden background");}catch{Caught++;}}
  public void OldDrawBackground(){try{try{throw new ArgumentException("hidden nested");}catch(ArgumentException){Caught++;}}finally{Finalized++;}}
  public void RenderTiles(){try{throw new IOException("hidden tiles");}catch(IOException){Caught++;}}
 }
 public static class TimeLogger {public static int Seen; public static void DrawException(Exception e){Seen++;}}
 public struct Position {public float X,Y;}
 public sealed class Player {public Position position=new(){X=160,Y=160};}
 public sealed class LightingState {public float r=0.5f,g=0.25f,b=0.125f,r2=1,g2=1,b2=1;public bool stopLight;}
 public static class Lighting {
  public static int firstTileX,firstTileY,offScreenTiles=2,Caught;
  public static LightingState[][] states=Enumerable.Range(0,30).Select(_=>Enumerable.Range(0,30).Select(_=>new LightingState()).ToArray()).ToArray();
  public static void LightTiles(){try{throw new IndexOutOfRangeException("hidden lighting");}catch{Caught++;}}
 }
}
namespace Terraria.World.Generation {
 public class GenerationProgress {public int Count;}
 public abstract class GenPass {public string Name="Fixture terrain";public abstract void Apply(GenerationProgress p);}
 public sealed class FixturePass:GenPass {public override void Apply(GenerationProgress p){p.Count++;}}
 public static class WorldGenerator {public static int GenerateWorld(){var p=new GenerationProgress();foreach(GenPass pass in new GenPass[]{new FixturePass()})pass.Apply(p);return p.Count;}}
}
