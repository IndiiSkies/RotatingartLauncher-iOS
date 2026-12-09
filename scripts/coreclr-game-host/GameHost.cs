using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace RotatingArtLauncher;

internal readonly record struct GameSurfaceSize(double Width, double Height);
internal readonly record struct GameSurfaceInsets(double Top, double Left, double Bottom, double Right);
internal static class CoreClrGamePlatform { internal static ulong PhysicalMemory; }
internal static class SdlInput
{
    [DllImport("__Internal", EntryPoint = "RAL_DrawableSize")]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool DrawableSize(out int width, out int height);
}

public static unsafe class CoreClrGameHost
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Callbacks
    {
        public uint Version, Size;
        public IntPtr Update, Scene, Text, Aim, Face, Pause, Hud;
    }
    private static Action? update, pause;
    private static Func<TouchScene>? scene;
    private static Func<bool>? text;
    private static Func<(double X, double Y)>? aim;
    private static Action<int>? face;
    private static Action<GameSurfaceInsets, GameSurfaceSize>? hud;
    private static bool resolverInstalled;
    [DllImport("__Internal", EntryPoint = "RAL_CoreClrLog")]
    private static extern void NativeLog(string message);

    public static void InitializeInterop()
    {
        if (resolverInstalled) return;
        NativeLibrary.SetDllImportResolver(typeof(CoreClrGameHost).Assembly, (name, _, _) =>
            name == "__Internal" ? NativeLibrary.GetMainProgramHandle() : IntPtr.Zero);
        resolverInstalled = true;
    }

    public static void ReportEntryError(Exception error) => NativeLog(error.ToString());

    public static int Run(string requestJson, IntPtr callbackTable)
    {
        GameLoadContext? context = null;
        try
        {
            InitializeInterop();
            NativeLog("managed game host entered");
            var request = JsonSerializer.Deserialize(requestJson, CoreClrProtocolJsonContext.Default.CoreClrGameRequest)
                ?? throw new InvalidDataException("The game launch request was empty.");
            if (request.ProtocolVersion != 1) throw new NotSupportedException("Unsupported game-host protocol.");
            if (!Path.GetFileName(request.AssemblyPath).Equals("tModLoader.Legacy.exe", StringComparison.OrdinalIgnoreCase))
                throw new NotSupportedException("The JIT backend currently supports the prepared Legacy game.");
            using var memory = new CoreClrMemoryMonitor(request.SaveDirectory);
            CoreClrGamePlatform.PhysicalMemory = request.PhysicalMemory;
            context = new GameLoadContext(Path.GetDirectoryName(request.AssemblyPath)!, false, null, true);
            AppDomain.CurrentDomain.AssemblyResolve += context.ResolveEmbeddedDependency;
            var assembly = context.LoadFromAssemblyPath(request.AssemblyPath);
            if (LegacyCoreClrCompatibility.RepairArchiveCache(assembly, request.AssemblyPath))
                NativeLog("applied in-memory Legacy archive-cache stack correction");
            if (LegacyCoreClrCompatibility.RepairActiveSoundHook(assembly, request.AssemblyPath))
                NativeLog("applied in-memory Legacy sound-hook boxing correction");
            if (LegacyCoreClrCompatibility.RepairMarbleSlabHook(assembly, request.AssemblyPath))
                NativeLog("applied in-memory Legacy marble-slab hook boxing correction");
            using var reflection = context.EnterContextualReflection();
            update = TerrariaCompatibility.TrackDrawable(assembly, request.Performance, request.Hdr);
            scene = TerrariaCompatibility.TrackTouchScene(assembly);
            text = TerrariaCompatibility.TrackTextInput(assembly);
            aim = TerrariaCompatibility.TrackAimOrigin(assembly);
            face = TerrariaCompatibility.TrackAimFacing(assembly);
            pause = TerrariaCompatibility.TrackPauseMenu(assembly, scene);
            hud = TerrariaCompatibility.TrackHudInsets(assembly);
            foreach (var name in new[] { nameof(Update), nameof(Scene), nameof(Text), nameof(Aim), nameof(Face), nameof(Pause), nameof(Hud) })
                RuntimeHelpers.PrepareMethod(typeof(CoreClrGameHost).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!.MethodHandle);
            var callbacks = new Callbacks
            {
                Version = 1, Size = (uint)Marshal.SizeOf<Callbacks>(),
                Update = (IntPtr)(delegate* unmanaged[Cdecl]<void>)&Update,
                Scene = (IntPtr)(delegate* unmanaged[Cdecl]<int>)&Scene,
                Text = (IntPtr)(delegate* unmanaged[Cdecl]<int>)&Text,
                Aim = (IntPtr)(delegate* unmanaged[Cdecl]<double*, double*, void>)&Aim,
                Face = (IntPtr)(delegate* unmanaged[Cdecl]<int, void>)&Face,
                Pause = (IntPtr)(delegate* unmanaged[Cdecl]<void>)&Pause,
                Hud = (IntPtr)(delegate* unmanaged[Cdecl]<double, double, double, double, double, double, void>)&Hud
            };
            Marshal.StructureToPtr(callbacks, callbackTable, false);
            Console.WriteLine("RAL: tModLoader startup mode CoreCLR JIT");
            NativeLog("tModLoader startup mode CoreCLR JIT");
            var entry = assembly.EntryPoint ?? throw new InvalidOperationException("The game has no entry point.");
            object?[]? args = entry.GetParameters().Length == 0 ? null :
                [new[] { "-tmlsavedirectory", request.SaveDirectory }];
            SynchronizationContext.SetSynchronizationContext(null);
            return entry.Invoke(null, args) is int code ? code : 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("RAL CoreCLR game: " + error);
            NativeLog(error.ToString());
            return -1;
        }
        finally
        {
            if (context is not null) AppDomain.CurrentDomain.AssemblyResolve -= context.ResolveEmbeddedDependency;
            update = pause = null; scene = null; text = null; aim = null; face = null; hud = null;
        }
    }

    private static void Report(Exception error) => Console.Error.WriteLine("RAL CoreCLR controls: " + error);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Update() { try { update?.Invoke(); } catch (Exception e) { Report(e); } }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Scene() { try { return (int)(scene?.Invoke() ?? TouchScene.Gameplay); } catch (Exception e) { Report(e); return 0; } }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Text() { try { return text?.Invoke() == true ? 1 : 0; } catch (Exception e) { Report(e); return 0; } }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Aim(double* x, double* y) { try { var p = aim?.Invoke() ?? (0.5, 0.5); *x = p.Item1; *y = p.Item2; } catch (Exception e) { Report(e); *x = *y = 0.5; } }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Face(int direction) { try { face?.Invoke(direction); } catch (Exception e) { Report(e); } }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Pause() { try { pause?.Invoke(); } catch (Exception e) { Report(e); } }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Hud(double top, double left, double bottom, double right, double width, double height)
    { try { hud?.Invoke(new(top, left, bottom, right), new(width, height)); } catch (Exception e) { Report(e); } }
}
