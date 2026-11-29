public static class Game {
 public static int Compute(ref int value) { value++; return value * 2; }
 public static void Main() { }
 public static void LeaveHook() { On.Game.Compute += (On.Game.orig_Compute orig, ref int x)=>99; }
 public static void CheckOriginal() { int x=1; if(Compute(ref x)!=4) throw new Exception("clear all"); }
 public static void Check() {
  var actor=new Actor(); On.Actor.hook_Value instanceHook=(orig,self,x)=>orig(self,x)+7; On.Actor.Value += instanceHook;
  if(actor.Value(3)!=13) throw new Exception("instance receiver"); On.Actor.Value -= instanceHook;
  try { On.Game.Missing += (On.Game.orig_Compute orig, ref int x)=>0; throw new Exception("missing guard"); }
  catch(NotSupportedException e) { if(!e.Message.Contains("On.Game::Missing")) throw; }
  On.Game.Missing -= null;
  int n=1; if(Compute(ref n)!=4 || n!=2) throw new Exception("original");
  On.Game.hook_Compute a=(On.Game.orig_Compute orig, ref int x)=>orig(ref x)+10;
  On.Game.hook_Compute b=(On.Game.orig_Compute orig, ref int x)=>orig(ref x)*3;
  On.Game.Compute+=a; On.Game.Compute+=b; n=1;
  if(Compute(ref n)!=42 || n!=2) throw new Exception("chain/ref");
  On.Game.Compute-=b; n=1; if(Compute(ref n)!=14) throw new Exception("remove");
  On.Game.Compute+=a; On.Game.Compute-=a; n=1; if(Compute(ref n)!=14) throw new Exception("duplicate removal");
  On.Game.Compute-=a; n=1; if(Compute(ref n)!=4) throw new Exception("restore original");
 }
}
namespace On { public static class Game {
 public delegate int orig_Compute(ref int value);
 public delegate int hook_Compute(orig_Compute orig, ref int value);
 public static event hook_Compute Missing { add {} remove {} }
 public static event hook_Compute Compute { add {} remove {} }
} }

public class Actor { public int Value(int x)=>x*2; }
namespace On { public static class Actor { public delegate int orig_Value(global::Actor self,int x); public delegate int hook_Value(orig_Value orig,global::Actor self,int x); public static event hook_Value Value { add {} remove {} } } }
