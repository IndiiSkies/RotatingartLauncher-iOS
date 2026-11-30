using System.Reflection;
using System.Runtime.InteropServices;

namespace LegacyHDR;

public static class HdrLighting
{
    private const BindingFlags Flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
    private static Action<float[],int,int,int,int,float>? copy;
    private static float[] pixels=[];
    private static ushort[] halfPixels=[];
    private static readonly float[] GridUV=new float[4];
    private static bool failed,reported;

    public static void BeforeInterface(object main)
    {
        if(failed || !Hint("RAL_HDR_LIGHTING",false))return;
        try
        {
            if(Read(main,"gameMenu") is not false || Read(main,"mapFullscreen") is true)return;
            var lighting=main.GetType().Assembly.GetType("Terraria.Lighting",true)!;
            if(Read(lighting,"states") is not Array states || states.Length==0 || states.GetValue(0) is not Array row)return;
            var screen=Read(main,"screenPosition")!;
            var px=(float)Read(screen,"X")!;var py=(float)Read(screen,"Y")!;
            var width=(int)Read(main,"screenWidth")!;var height=(int)Read(main,"screenHeight")!;
            var zoom=Read(Read(main,"GameViewMatrix"),"Zoom");
            var zx=Read(zoom,"X") is float x?Math.Max(x,0.01f):1f;
            var zy=Read(zoom,"Y") is float y?Math.Max(y,0.01f):1f;
            var left=(int)Read(lighting,"firstTileX")!;var top=(int)Read(lighting,"firstTileY")!;
            var border=(int)Read(lighting,"offScreenTiles")!;
            var worldX=px+width*0.5f*(1-1/zx);var worldY=py+height*0.5f*(1-1/zy);
            var startX=Math.Clamp((int)MathF.Floor(worldX/16)-left+border-1,0,states.Length-1);
            var startY=Math.Clamp((int)MathF.Floor(worldY/16)-top+border-1,0,row.Length-1);
            var columns=Math.Min((int)MathF.Ceiling(width/zx/16)+3,states.Length-startX);
            var rows=Math.Min((int)MathF.Ceiling(height/zy/16)+3,row.Length-startY);
            if(columns<=0||rows<=0)return;
            var length=checked(columns*rows*4);
            if(pixels.Length!=length){pixels=new float[length];halfPixels=new ushort[length];}
            copy??=lighting.GetMethod("RALCopyHDRLight",Flags)!.CreateDelegate<Action<float[],int,int,int,int,float>>();
            copy(pixels,startX,startY,columns,rows,(float)Read(lighting,"brightness")!);
            // A mod can supply invalid lighting. Do not send NaN/Infinity to Metal.
            for(var i=0;i<length;i++)halfPixels[i]=BitConverter.HalfToUInt16Bits((Half)(float.IsFinite(pixels[i])?Math.Clamp(pixels[i],0,16):0));
            GridUV[0]=(worldX/16-left+border-startX)/columns;
            GridUV[1]=(worldY/16-top+border-startY)/rows;
            GridUV[2]=width/zx/16/columns;GridUV[3]=height/zy/16/rows;
            var device=Read(main,"GraphicsDevice")!;
            var handle=(IntPtr)Read(device,"GLDevice")!;
            if(Apply(handle,halfPixels,columns,rows,GridUV)!=0 && !reported)
            {
                reported=true;
                Console.WriteLine($"RAL HDR: raw engine lighting {columns}x{rows}, peak {pixels.Max():F3}; world pass before SDR HUD");
            }
        }
        catch(Exception error)
        {
            failed=true;Console.Error.WriteLine("RAL HDR: world lighting disabled after error: "+error);
        }
    }

    private static object? Read(object? owner,string name)
    {
        if(owner is null)return null;
        var type=owner as Type??owner.GetType();var instance=owner is Type?null:owner;
        for(var current=type;current is not null;current=current.BaseType)
        {
            var field=current.GetField(name,Flags|BindingFlags.DeclaredOnly);
            if(field is not null)return field.GetValue(field.IsStatic?null:instance);
            var property=current.GetProperty(name,Flags|BindingFlags.DeclaredOnly);
            if(property?.GetIndexParameters().Length==0)return property.GetValue(instance);
        }
        return null;
    }
    [DllImport("__Internal",EntryPoint="SDL_GetHintBoolean")]
    [return:MarshalAs(UnmanagedType.I1)]
    private static extern bool Hint([MarshalAs(UnmanagedType.LPUTF8Str)]string name,[MarshalAs(UnmanagedType.I1)]bool fallback);
    [DllImport("__Internal",EntryPoint="RAL_HDRApply")]
    private static extern int Apply(IntPtr device,[In]ushort[] pixels,int width,int height,[In]float[] gridUV);
}
