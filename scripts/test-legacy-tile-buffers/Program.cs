using Mono.Cecil;
using Mono.Cecil.Cil;
static void Check(bool value,string message){if(!value)throw new Exception(message);}
using var game=AssemblyDefinition.ReadAssembly(args[0]);
var tile=game.MainModule.GetType("Terraria.Graphics.TileBatch");
var helpers=tile.Methods.Where(m=>m.Name.StartsWith("UploadTileBatch")).ToArray();
Check(helpers.Length==3,"Expected vertex uploads in both paths and sorted index upload");
foreach(var name in new[]{"DrawBatch","SortedDrawBatch","SortAndApplyIndexData"}){
 var method=tile.Methods.Single(m=>m.Name==name);
 Check(method.Body.Instructions.Count(i=>i.Operand is MethodReference m&&m.Name.StartsWith("UploadTileBatch"))==1,"Missing safe upload in "+name);
 Check(!method.Body.Instructions.Any(i=>i.Operand is MethodReference m&&m.Name=="SetData"),"Unsafe direct upload remains in "+name);
}
foreach(var helper in helpers){
 var upload=helper.Body.Instructions.Single(i=>i.Operand is MethodReference m&&m.Name=="SetData");
 var target=(MethodReference)upload.Operand;
 Check(target.DeclaringType.Name.StartsWith("Dynamic"),"Upload must use the dynamic buffer API");
 Check(target.Parameters.Count==4&&upload.Previous.OpCode==OpCodes.Ldc_I4_1,"Upload must discard the previous backing buffer");
 Check(helper.Body.Instructions.Any(i=>i.OpCode==OpCodes.Castclass),"Receiver must be explicitly checked");
 // Model SDL GPU's deferred upload and draw scheduling using the option
 // encoded by the actual helper. A short final batch must not change an
 // earlier draw, even when both updates are submitted before rendering.
 int[] backing=new int[8];var uploads=new List<Action>();var draws=new List<(int[] Buffer,int Count)>();
 var discard=upload.Previous.OpCode==OpCodes.Ldc_I4_1;
 foreach(var batch in new[]{new[]{11,12,13,14},new[]{21,22}}){
  if(discard)backing=new int[8];
  var destination=backing;uploads.Add(()=>batch.CopyTo(destination,0));draws.Add((backing,batch.Length));
 }
 foreach(var transfer in uploads)transfer();
 Check(draws[0].Buffer.Take(draws[0].Count).SequenceEqual(new[]{11,12,13,14}),"Later upload corrupted an earlier draw");
 Check(draws[1].Buffer.Take(draws[1].Count).SequenceEqual(new[]{21,22}),"Final partial batch lost");
}
Console.WriteLine("PASS both terrain paths, sorted indices, checked receivers and queued partial-batch isolation");
