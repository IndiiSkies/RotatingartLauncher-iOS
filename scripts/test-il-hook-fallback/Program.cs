using System.Reflection;
using System.Runtime.Loader;
using Mono.Cecil;
using Mono.Cecil.Cil;
static void Check(bool pass,string error){if(!pass)throw new Exception(error);}
var path=Path.GetFullPath(args[0]);
using(var module=ModuleDefinition.ReadModule(path)){
 var type=module.GetType("MonoMod.RuntimeDetour.HookGen.HookEndpointManager");
 foreach(var method in type.Methods.Where(m=>m.Name is "Modify" or "Unmodify")){
  Check(!method.Body.Instructions.Any(i=>i.Operand is MethodReference m && m.DeclaringType.FullName.StartsWith("MonoMod.RuntimeDetour")),"IL fallback still reaches detour machinery");
  Check(!method.Body.Instructions.Any(i=>i.OpCode==OpCodes.Throw),"IL fallback still throws");
 }
}
var context=new AssemblyLoadContext("il-hook-fallback-test",true);
context.Resolving+=(_,name)=>File.Exists(Path.Combine(Path.GetDirectoryName(path)!,name.Name+".dll"))?context.LoadFromAssemblyPath(Path.Combine(Path.GetDirectoryName(path)!,name.Name+".dll")):null;
var loaded=context.LoadFromAssemblyPath(path);
var endpoints=loaded.GetType("MonoMod.RuntimeDetour.HookGen.HookEndpointManager",true)!;
var target=typeof(Fixture).GetMethod(nameof(Fixture.Original))!;
Action callback=()=>throw new Exception("Unsupported manipulator must not execute");
var errors=new StringWriter();var previous=Console.Error;Console.SetError(errors);
try{
 foreach(var generic in new[]{false,true}){
  MethodInfo Method(string name){var method=endpoints.GetMethods().Single(m=>m.Name==name&&m.IsGenericMethodDefinition==generic);return generic?method.MakeGenericMethod(typeof(Action)):method;}
  var add=Method("Modify");var remove=Method("Unmodify");
  remove.Invoke(null,[target,callback]);
  add.Invoke(null,[target,callback]);add.Invoke(null,[target,callback]);
  remove.Invoke(null,[target,callback]);remove.Invoke(null,[target,callback]);
  Check(Fixture.Original(41)==42,"original method behavior changed");
 }
}finally{Console.SetError(previous);}
Check(errors.ToString().Contains("skipped unsupported Legacy IL hook"),"missing skip diagnostic");
Console.WriteLine("PASS: generic/non-generic IL registration, repeated removal, no callback execution, unchanged original method");
public static class Fixture{public static int Original(int value)=>value+1;}
