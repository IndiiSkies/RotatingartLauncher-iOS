using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

namespace RotatingArtLauncher;

internal static class GameRuntime
{
    [DllImport("__Internal", EntryPoint = "SDL_SetMainReady")]
    private static extern void SetMainReady();

    [DllImport("__Internal", EntryPoint = "SDL_SetiOSEventPump")]
    private static extern void SetEventPump([MarshalAs(UnmanagedType.I1)] bool enabled);

    [DllImport("__Internal", EntryPoint = "SDL_SetHint")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SetHint(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string value);

    [DllImport("__Internal", EntryPoint = "SDL_Quit")]
    private static extern void Quit();

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The project copies the .NET libraries for external games.")]
    public static int Run(GameEntry game)
    {
        if (!Foundation.NSThread.IsMain)
            throw new InvalidOperationException("SDL games must start on the iOS main thread.");

        var directory = Path.GetDirectoryName(game.AssemblyPath)!;
        var previousDirectory = Directory.GetCurrentDirectory();
        var context = new GameLoadContext(directory);
        SetMainReady();
        SetEventPump(true);
        SetHint("SDL_TOUCH_MOUSE_EVENTS", "1");
        SetHint("SDL_ACCELEROMETER_AS_JOYSTICK", "0");
        SetHint("FNA3D_FORCE_DRIVER", "OpenGL");
        SetHint("FNA3D_OPENGL_FORCE_ES3", "1");
        SetHint("RAL_GAME_ROOT", Path.EndsInDirectorySeparator(directory) ? directory : directory + "/");
        AppDomain.CurrentDomain.AssemblyResolve += context.ResolveEmbeddedDependency;
        try
        {
            Directory.SetCurrentDirectory(directory);
            var assembly = context.LoadFromAssemblyPath(game.AssemblyPath);
            using var reflection = context.EnterContextualReflection();
            var entry = assembly.EntryPoint ?? throw new InvalidOperationException("This assembly has no entry point.");
            var parameters = entry.GetParameters();
            object?[]? arguments = parameters.Length switch
            {
                0 => null,
                1 when parameters[0].ParameterType == typeof(string[]) => [Array.Empty<string>()],
                _ => throw new NotSupportedException("The assembly has an unsupported entry point signature.")
            };
            return entry.Invoke(null, arguments) is int exitCode ? exitCode : 0;
        }
        finally
        {
            AppDomain.CurrentDomain.AssemblyResolve -= context.ResolveEmbeddedDependency;
            Quit();
            SetHint("RAL_GAME_ROOT", "");
            SetEventPump(false);
            Directory.SetCurrentDirectory(previousDirectory);
        }
    }

    private sealed class GameLoadContext(string directory) : AssemblyLoadContext
    {
        protected override Assembly? Load(AssemblyName name)
        {
            if (name.Name is not { Length: > 0 } simpleName ||
                simpleName != Path.GetFileName(simpleName) || simpleName is "." or "..")
                return null;

            // Keep framework types shared with the host and resolve game libraries locally.
            if (simpleName is "mscorlib" or "netstandard" or "System" ||
                simpleName.StartsWith("System.", StringComparison.Ordinal) ||
                simpleName.StartsWith("Microsoft.Win32.", StringComparison.Ordinal))
            {
                try
                {
                    return Default.LoadFromAssemblyName(name);
                }
                catch (FileNotFoundException)
                {
                    // Some games carry framework-adjacent NuGet dependencies.
                }
            }

            return LoadLocalAssembly(simpleName);
        }

        // Desktop titles sometimes load embedded dependencies with Assembly.Load(byte[]).
        // Mono gives those assemblies an isolated context, which still needs the game's libraries.
        public Assembly? ResolveEmbeddedDependency(object? sender, ResolveEventArgs args)
        {
            if (args.RequestingAssembly is not { Location.Length: 0 } requesting ||
                GetLoadContext(requesting) == Default)
                return null;

            var simpleName = new AssemblyName(args.Name).Name;
            return simpleName is null ? null : LoadLocalAssembly(simpleName);
        }

        [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The project copies the .NET libraries for external games.")]
        private Assembly? LoadLocalAssembly(string simpleName)
        {
            if (simpleName != Path.GetFileName(simpleName) || simpleName is "." or "..")
                return null;
            var loaded = Assemblies.FirstOrDefault(assembly => assembly.GetName().Name == simpleName);
            if (loaded is not null)
                return loaded;

            var path = Path.Combine(directory, simpleName + ".dll");
            return File.Exists(path) ? LoadFromAssemblyPath(path) : null;
        }

        protected override IntPtr LoadUnmanagedDll(string name)
        {
            return name switch
            {
                "SDL3" or "FNA3D" or "FAudio" or "theorafile" or "libtheorafile" => NativeLibrary.GetMainProgramHandle(),
                _ => IntPtr.Zero
            };
        }
    }
}
