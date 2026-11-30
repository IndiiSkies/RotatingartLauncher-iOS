using LegacyDiagnostics;
using Microsoft.Xna.Framework.Graphics;

var device=new GraphicsDevice();
var original=new DynamicVertexBuffer(device,new VertexDeclaration(),16,BufferUsage.WriteOnly);
IsolatedTileBuffers.Upload(original,new[]{10,20,30,40},1,2);
var first=device.Vertex!;
Check(first!=original && first.Data.SequenceEqual(new[]{20,30}),"first upload not isolated or wrong slice");
IsolatedTileBuffers.Upload(original,new[]{99},0,1);
Check(device.Vertex!=first && device.Vertex!.Data.SequenceEqual(new[]{99}),"second upload overwrote the first batch");
Check(first.Disposed && !original.Disposed,"retired temporary buffer or original ownership incorrect");
var indices=new DynamicIndexBuffer(device,IndexElementSize.SixteenBits,24,BufferUsage.WriteOnly);
IsolatedTileBuffers.Upload(indices,new short[]{0,1,2},0,3);
var oldIndex=device.Indices!;
IsolatedTileBuffers.Upload(indices,new short[]{3,2,1},0,3);
Check(oldIndex!=device.Indices && oldIndex.Disposed && !indices.Disposed,"index isolation/retirement failed");
Check(device.Indices!.Data.SequenceEqual(new[]{3,2,1}),"new index binding has wrong data");
Console.WriteLine("PASS: partial vertex/index uploads use separate buffers, bind the new data, retire previous temporaries and preserve original ownership");
static void Check(bool value,string message){if(!value)throw new Exception(message);}

namespace Microsoft.Xna.Framework.Graphics
{
 public enum BufferUsage{None,WriteOnly}
 public enum IndexElementSize{SixteenBits,ThirtyTwoBits}
 public sealed class VertexDeclaration{}
 public sealed class GraphicsDevice
 {
  public DynamicVertexBuffer? Vertex;
  public DynamicIndexBuffer? Indices{get;set;}
  public void SetVertexBuffer(DynamicVertexBuffer buffer)=>Vertex=buffer;
 }
 public sealed class DynamicVertexBuffer:IDisposable
 {
  public GraphicsDevice GraphicsDevice{get;}public VertexDeclaration VertexDeclaration{get;}public int VertexCount{get;}
  public int[] Data=[];public bool Disposed;
  public DynamicVertexBuffer(GraphicsDevice device,VertexDeclaration declaration,int count,BufferUsage usage){GraphicsDevice=device;VertexDeclaration=declaration;VertexCount=count;}
  public void SetData<T>(T[] data,int start,int count)=>Data=data.Skip(start).Take(count).Select(x=>Convert.ToInt32(x)).ToArray();
  public void Dispose()=>Disposed=true;
 }
 public sealed class DynamicIndexBuffer:IDisposable
 {
  public GraphicsDevice GraphicsDevice{get;}public IndexElementSize IndexElementSize{get;}public int IndexCount{get;}
  public int[] Data=[];public bool Disposed;
  public DynamicIndexBuffer(GraphicsDevice device,IndexElementSize size,int count,BufferUsage usage){GraphicsDevice=device;IndexElementSize=size;IndexCount=count;}
  public void SetData<T>(T[] data,int start,int count)=>Data=data.Skip(start).Take(count).Select(x=>Convert.ToInt32(x)).ToArray();
  public void Dispose()=>Disposed=true;
 }
}
