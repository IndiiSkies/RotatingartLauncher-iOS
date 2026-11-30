using System.Reflection;
using System.Runtime.CompilerServices;

namespace LegacyDiagnostics;

// Temporary comparison only: give each queued tile batch its own backing buffer.
// Retain the original buffer objects so the game's ownership remains unchanged.
public static class IsolatedTileBuffers
{
    private sealed class LastUpload { public IDisposable? Buffer; }
    private static readonly ConditionalWeakTable<object,LastUpload> Previous=new();

    public static void Upload(object original,Array data,int start,int count)
    {
        var type=original.GetType();var device=type.GetProperty("GraphicsDevice")!.GetValue(original)!;
        var vertex=type.GetProperty("VertexDeclaration") is not null;
        var bufferType=type.Assembly.GetType("Microsoft.Xna.Framework.Graphics."+(vertex?"DynamicVertexBuffer":"DynamicIndexBuffer"),true)!;
        var usage=type.Assembly.GetType("Microsoft.Xna.Framework.Graphics.BufferUsage",true)!;
        var shape=type.GetProperty(vertex?"VertexDeclaration":"IndexElementSize")!.GetValue(original)!;
        var capacity=type.GetProperty(vertex?"VertexCount":"IndexCount")!.GetValue(original)!;
        var constructor=bufferType.GetConstructors().Single(c=>c.GetParameters().Length==4 && c.GetParameters()[1].ParameterType==shape.GetType());
        var fresh=(IDisposable)constructor.Invoke(new[]{device,shape,capacity,Enum.ToObject(usage,1)});
        try
        {
            var upload=bufferType.GetMethods().Single(m=>m.Name=="SetData" && m.IsGenericMethodDefinition && m.GetParameters().Length==3)
                .MakeGenericMethod(data.GetType().GetElementType()!);
            upload.Invoke(fresh,new object[]{data,start,count});
            if(vertex)device.GetType().GetMethods().Single(m=>m.Name=="SetVertexBuffer" && m.GetParameters().Length==1).Invoke(device,new object[]{fresh});
            else device.GetType().GetProperty("Indices")!.SetValue(device,fresh);
            var last=Previous.GetOrCreateValue(original);last.Buffer?.Dispose();last.Buffer=fresh;
        }
        catch { fresh.Dispose();throw; }
    }
}
