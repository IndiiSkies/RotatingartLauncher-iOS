using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace LegacyDiagnostics;

public static class RenderTrace
{
    private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static long nextFrame;
    private static readonly HashSet<string> Reported = new();
    private static int exceptionCount;

    public static void Frame(object main)
    {
        try
        {
            var now = Environment.TickCount64;
            if (now < nextFrame) return;
            nextFrame = now + 2000;
            var type = main.GetType();
            var device = Read(main, "GraphicsDevice");
            var pp = Read(device, "PresentationParameters");
            var sb = new StringBuilder("RALDIAG FRAME ");
            void Add(string name, object? value) => sb.Append(name).Append('=').Append(value ?? "null").Append(' ');
            Add("screen", $"{Read(main,"screenWidth")}x{Read(main,"screenHeight")}");
            Add("backbuffer", $"{Read(pp,"BackBufferWidth")}x{Read(pp,"BackBufferHeight")}");
            Add("viewport", Read(device,"Viewport"));
            foreach (var name in new[] { "gameMenu", "gamePaused", "drawToScreen", "targetSet", "offScreenRange", "render", "renderCount", "renderNow", "BackgroundEnabled", "gfxQuality", "screenPosition", "sceneBackgroundPos", "GameZoomTarget", "ForcedMinimumZoom", "firstTileX", "lastTileX", "firstTileY", "lastTileY", "jungleTiles", "mushroomTiles", "snowTiles" }) Add(name, Read(main,name));
            foreach (var name in new[] { "backgroundTarget", "blackTarget", "tileTarget", "wallTarget", "screenTarget", "blackTileTexture" }) Add(name, Texture(Read(main,name)));
            var index = Read(main,"background");
            if (index is int i && Read(main,"backgroundTexture") is Array textures && i >= 0 && i < textures.Length) Add("surfaceBackground", i+":"+Texture(textures.GetValue(i)));
            var lighting = type.Assembly.GetType("Terraria.Lighting");
            if (lighting is not null)
            {
                foreach (var name in new[] { "lightMode", "brightness", "defBrightness", "firstTileX", "firstTileY", "lastTileX", "lastTileY" }) Add("lighting."+name,Read(lighting,name));
                if (Read(lighting,"states") is Array states) Add("lighting.states", states.Length+"x"+((states.Length>0?states.GetValue(0):null) is Array row?row.Length:0));
            }
            Add("drawExceptions",exceptionCount);Add("memory",Memory());
            Console.Error.WriteLine(sb.ToString());
        }
        catch (Exception e) { Console.Error.WriteLine("RALDIAG probe error: "+e.Message); }
    }

    public static void Suppressed(object error, string location)
    {
        try
        {
            Interlocked.Increment(ref exceptionCount);
            var text=location+": "+error;
            lock (Reported)
            {
                if (Reported.Count>=64 || !Reported.Add(text)) return;
            }
            Console.Error.WriteLine("RALDIAG SUPPRESSED "+text);
        }
        catch { /* Diagnostics must never change a catch handler's behavior. */ }
    }

    public static void GenerationPass(object pass)
    {
        try { Console.Error.WriteLine("RALDIAG WORLDGEN "+Read(pass,"Name")+" "+Memory()); }
        catch { }
    }

    private static string Memory() => $"headroomMiB={(OperatingSystem.IsIOS()?(long)AvailableMemory()>>20:-1)} managedMiB={GC.GetTotalMemory(false)>>20} allocatedMiB={GC.GetTotalAllocatedBytes()>>20} fullGC={GC.CollectionCount(GC.MaxGeneration)}";
    private static string Texture(object? value) => value is null?"null":$"{Read(value,"Width")}x{Read(value,"Height")},disposed:{Read(value,"IsDisposed")},format:{Read(value,"Format")},handle:{Read(value,"texture")},deferred:{Read(value,"deferredUpload") is not null}";
    private static object? Read(object? owner,string name)
    {
        if(owner is null)return null;
        var type=owner as Type??owner.GetType();var instance=owner is Type?null:owner;
        for(var current=type;current is not null;current=current.BaseType)
        {
            var field=current.GetField(name,Flags|BindingFlags.DeclaredOnly);
            if(field is not null && (field.IsStatic || instance is not null))return field.GetValue(field.IsStatic?null:instance);
            var property=current.GetProperty(name,Flags|BindingFlags.DeclaredOnly);
            if(property?.GetIndexParameters().Length==0 && (property.GetMethod?.IsStatic is true || instance is not null))return property.GetValue(instance);
        }
        return null;
    }
    [DllImport("/usr/lib/libSystem.B.dylib",EntryPoint="os_proc_available_memory")]
    private static extern nuint AvailableMemory();
}
