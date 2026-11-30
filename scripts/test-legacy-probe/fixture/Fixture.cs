namespace Terraria {
 public sealed class Main {
  public static int Caught, Finalized;
  public static int screenWidth=800,screenHeight=600;
  public int renderCount=42;
  public void DoDraw(){RenderBackground();OldDrawBackground();RenderTiles();}
  public void RenderBackground(){try{throw new InvalidOperationException("hidden background");}catch{Caught++;}}
  public void OldDrawBackground(){try{try{throw new ArgumentException("hidden nested");}catch(ArgumentException){Caught++;}}finally{Finalized++;}}
  public void RenderTiles(){try{throw new IOException("hidden tiles");}catch(IOException){Caught++;}}
 }
 public static class TimeLogger {public static int Seen; public static void DrawException(Exception e){Seen++;}}
 public static class Lighting {public static int Caught; public static void LightTiles(){try{throw new IndexOutOfRangeException("hidden lighting");}catch{Caught++;}}}
}
namespace Terraria.World.Generation {
 public class GenerationProgress {public int Count;}
 public abstract class GenPass {public string Name="Fixture terrain";public abstract void Apply(GenerationProgress p);}
 public sealed class FixturePass:GenPass {public override void Apply(GenerationProgress p){p.Count++;}}
 public static class WorldGenerator {public static int GenerateWorld(){var p=new GenerationProgress();foreach(GenPass pass in new GenPass[]{new FixturePass()})pass.Apply(p);return p.Count;}}
}
