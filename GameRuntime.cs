using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Foundation;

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

    [DllImport("__Internal", EntryPoint = "RAL_LogMemory")]
    private static extern void LogMemory(ulong managedLive, ulong managedAllocated, int fullCollections);

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The project copies the .NET libraries for external games.")]
    public static int Run(GameEntry game, InputProfile profile)
    {
        if (!Foundation.NSThread.IsMain)
            throw new InvalidOperationException("SDL games must start on the iOS main thread.");

        var directory = Path.GetDirectoryName(game.AssemblyPath)!;
        var previousDirectory = Directory.GetCurrentDirectory();
        var tModLoader = TModLoaderCompatibility.Validate(game.AssemblyPath);
        var terrariaImage = TerrariaCompatibility.PrepareExecutable(game.AssemblyPath);
        var terrariaAotPath = terrariaImage is not null ? BundledTerrariaAssembly() : null;
        var context = new GameLoadContext(directory, terrariaImage is not null, terrariaAotPath, tModLoader);
        SetMainReady();
        SetEventPump(true);
        SetHint("SDL_TOUCH_MOUSE_EVENTS", profile.Get("Touch", "On") == "Off" ? "1" : "0");
        SetHint("SDL_ACCELEROMETER_AS_JOYSTICK", "0");
        var useMetal = (terrariaImage is not null || tModLoader) && profile.Get("Renderer") != "OpenGL ES" &&
            SdlInput.MetalAvailable();
        var hdr = useMetal && tModLoader && profile.Get("HDR", "Automatic") != "Off" &&
            SdlInput.HdrPotentialHeadroom() > 1.0;
        SetHint("RAL_HDR_LIGHTING", hdr ? "1" : "0");
        SetHint("FNA3D_ENABLE_HDR_COLORSPACE", hdr ? "1" : "0");
        Console.WriteLine($"RAL: HDR lighting {(hdr ? "enabled" : "SDR fallback")}");
        // The archived XR build is the runtime baseline; see scripts/legacy-baseline.json.
        var preferPerformance = tModLoader && profile.Get("Performance", "On") != "Off";
        var limitedMemory = NSProcessInfo.ProcessInfo.PhysicalMemory <= 4UL * 1024 * 1024 * 1024;
        var compressTextures = useMetal && tModLoader && (profile.Get("TextureMemory", "Automatic") switch
        {
            "Compress" => true,
            "Automatic" => limitedMemory,
            _ => false
        });
        SetHint("RAL_COMPRESS_TEXTURES", compressTextures ? "1" : "0");
        var renderPercent = terrariaImage is null && !tModLoader ? 100 : profile.Get("RenderScale") switch
        {
            "50%" => 50,
            "75%" => 75,
            "Native" => 100,
            _ => preferPerformance ? 50 : SdlInput.AutomaticRenderPercent(useMetal)
        };
        var renderer = useMetal ? "Metal" : "OpenGL";
        SetHint("FNA3D_FORCE_DRIVER", renderer);
        SetHint("RAL_RENDER_SCALE", (renderPercent / 100.0).ToString(CultureInfo.InvariantCulture));
        Console.WriteLine($"RAL: {renderer} at {renderPercent}% render scale");
        SetHint("FNA3D_OPENGL_FORCE_ES3", "1");
        SetHint("RAL_GAME_ROOT", Path.EndsInDirectorySeparator(directory) ? directory : directory + "/");
        AppDomain.CurrentDomain.AssemblyResolve += context.ResolveEmbeddedDependency;
        if (terrariaAotPath is not null)
        {
            AssemblyLoadContext.Default.Resolving += context.ResolveBundledDependency;
            AssemblyLoadContext.Default.ResolvingUnmanagedDll += context.ResolveBundledNativeLibrary;
        }
        var previousHighDpi = Environment.GetEnvironmentVariable("FNA_GRAPHICS_ENABLE_HIGHDPI");
        if (terrariaImage is not null || tModLoader)
            Environment.SetEnvironmentVariable("FNA_GRAPHICS_ENABLE_HIGHDPI", "1");
        try
        {
            // Keep sampling when the game thread is busy entering the world.
            using var memoryTrace = NSProcessInfo.ProcessInfo.Arguments.Contains("--ral-memory-trace", StringComparer.Ordinal)
                ? new Timer(_ => LogMemory((ulong)GC.GetTotalMemory(false),
                    (ulong)GC.GetTotalAllocatedBytes(false), GC.CollectionCount(GC.MaxGeneration)),
                    null, TimeSpan.Zero, TimeSpan.FromMilliseconds(250))
                : null;
            using var controls = new GameControls(profile);
            Directory.SetCurrentDirectory(directory);
            using var patchedImage = terrariaImage is not null && terrariaAotPath is null
                ? new MemoryStream(terrariaImage, writable: false) : null;
            // XNB readers resolve assembly names on worker threads. Share the
            // default context for the bundled game and its compiled references.
            var loadContext = terrariaAotPath is null ? context : AssemblyLoadContext.Default;
            var assembly = patchedImage is null
                ? loadContext.LoadFromAssemblyPath(terrariaAotPath ?? game.AssemblyPath)
                : loadContext.LoadFromStream(patchedImage);
            using var reflection = loadContext.EnterContextualReflection();
            if (terrariaImage is not null)
            {
                Console.WriteLine($"RAL: Terraria startup mode {(terrariaAotPath is null ? "interpreter" : "bundled Mono AOT")}");
                context.EmbeddedLibraryOwner = assembly;
            }
            if (terrariaImage is not null || tModLoader)
            {
                controls.UpdateDisplay = TerrariaCompatibility.TrackDrawable(assembly, preferPerformance, hdr);
                controls.ReadTouchScene = TerrariaCompatibility.TrackTouchScene(assembly);
                controls.ReadAimOrigin = TerrariaCompatibility.TrackAimOrigin(assembly);
                controls.FaceAim = TerrariaCompatibility.TrackAimFacing(assembly);
                controls.ReadTextInput = TerrariaCompatibility.TrackTextInput(assembly);
                controls.TogglePauseMenu = TerrariaCompatibility.TrackPauseMenu(assembly, controls.ReadTouchScene);
                if (tModLoader)
                    controls.ApplyHudInsets = TerrariaCompatibility.TrackHudInsets(assembly);
            }
            if (tModLoader)
                Console.WriteLine("RAL: tModLoader startup mode interpreter");

            var entry = assembly.EntryPoint ?? throw new InvalidOperationException("This assembly has no entry point.");
            var parameters = entry.GetParameters();
            object?[]? arguments = parameters.Length switch
            {
                0 => null,
                1 when tModLoader && parameters[0].ParameterType == typeof(string[]) =>
                    [new[] { "-tmlsavedirectory", TModLoaderCompatibility.SaveDirectory(game.AssemblyPath) }],
                1 when parameters[0].ParameterType == typeof(string[]) => [Array.Empty<string>()],
                _ => throw new NotSupportedException("The assembly has an unsupported entry point signature.")
            };
            var synchronization = SynchronizationContext.Current;
            try
            {
                // ReLogic queues GPU work through its own main-thread dispatcher.
                // Task.Yield must resume on the pool, as it does on desktop.
                if (tModLoader)
                    SynchronizationContext.SetSynchronizationContext(null);
                return entry.Invoke(null, arguments) is int exitCode ? exitCode : 0;
            }
            finally
            {
                if (tModLoader)
                    SynchronizationContext.SetSynchronizationContext(synchronization);
            }
        }
        finally
        {
            AppDomain.CurrentDomain.AssemblyResolve -= context.ResolveEmbeddedDependency;
            if (terrariaAotPath is not null)
            {
                AssemblyLoadContext.Default.Resolving -= context.ResolveBundledDependency;
                AssemblyLoadContext.Default.ResolvingUnmanagedDll -= context.ResolveBundledNativeLibrary;
            }
            Quit();
            if (terrariaImage is not null || tModLoader)
                Environment.SetEnvironmentVariable("FNA_GRAPHICS_ENABLE_HIGHDPI", previousHighDpi);
            SetHint("RAL_GAME_ROOT", "");
            SetHint("RAL_RENDER_SCALE", "1");
            SetHint("RAL_HDR_LIGHTING", "0");
            SetHint("FNA3D_ENABLE_HDR_COLORSPACE", "0");
            SetEventPump(false);
            Directory.SetCurrentDirectory(previousDirectory);
        }
    }

    private static string? BundledTerrariaAssembly()
    {
#if TERRARIA_AOT
        var path = Path.Combine(NSBundle.MainBundle.BundlePath, "Terraria.dll");
        return File.Exists(path) ? path : null;
#else
        return null;
#endif
    }

    private sealed class GameLoadContext(string directory, bool terrariaCompatibility, string? terrariaAotPath, bool tModLoader) : AssemblyLoadContext
    {
        public Assembly? EmbeddedLibraryOwner { get; set; }

        public Assembly? ResolveBundledDependency(AssemblyLoadContext _, AssemblyName name) =>
            name.Name is { Length: > 0 } simpleName ? LoadGameAssembly(simpleName) : null;

        public IntPtr ResolveBundledNativeLibrary(Assembly _, string name) => LoadUnmanagedDll(name);

        protected override Assembly? Load(AssemblyName name)
        {
            if (name.Name is not { Length: > 0 } simpleName ||
                simpleName != Path.GetFileName(simpleName) || simpleName is "." or "..")
                return null;

            if (terrariaCompatibility && simpleName == "Newtonsoft.Json")
                return typeof(Newtonsoft.Json.JsonConvert).Assembly;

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

            return LoadGameAssembly(simpleName);
        }

        // Desktop titles sometimes load embedded dependencies with Assembly.Load(byte[]).
        // Mono gives those assemblies an isolated context, which still needs the game's libraries.
        public Assembly? ResolveEmbeddedDependency(object? sender, ResolveEventArgs args)
        {
            var simpleName = new AssemblyName(args.Name).Name;
            // FNA resolves XNB reader types by assembly name, including on worker threads.
            if (simpleName == "FNA" || ((terrariaCompatibility || tModLoader) && simpleName == "ReLogic"))
                return LoadGameAssembly(simpleName);

            // A mod's collectible context can request tModLoader's own libraries.
            // Mono sometimes reports CoreLib as the requester during metadata inspection.
            if (tModLoader && simpleName is not null)
                return LoadGameAssembly(simpleName);

            if (args.RequestingAssembly is not { Location.Length: 0 } requesting ||
                GetLoadContext(requesting) == Default)
                return null;

            return simpleName is null ? null : LoadGameAssembly(simpleName);
        }

        [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The project copies the .NET libraries for external games.")]
        private Assembly? LoadGameAssembly(string simpleName)
        {
            if (simpleName != Path.GetFileName(simpleName) || simpleName is "." or "..")
                return null;
            var loaded = Assemblies.FirstOrDefault(assembly => assembly.GetName().Name == simpleName);
            if (loaded is not null)
                return loaded;

            if (terrariaAotPath is not null)
            {
                var bundled = Path.Combine(Path.GetDirectoryName(terrariaAotPath)!, simpleName + ".dll");
                if (File.Exists(bundled))
                    return Default.LoadFromAssemblyPath(bundled);
            }

            var path = Path.Combine(directory, simpleName + ".dll");
            if (File.Exists(path))
                return LoadFromAssemblyPath(path);

            if (tModLoader)
                return FindTModLoaderDependency(simpleName);

            // Terraria's desktop resolver uses Assembly.Load(byte[]), which isolates
            // dependencies. Load its embedded libraries in the game context instead.
            if (EmbeddedLibraryOwner is not { } owner)
                return null;

            var resource = owner.GetManifestResourceNames().FirstOrDefault(name =>
                name.StartsWith("Terraria.Libraries.", StringComparison.Ordinal) &&
                name.EndsWith("." + simpleName + ".dll", StringComparison.OrdinalIgnoreCase));
            if (resource is null)
                return null;
            using var embedded = owner.GetManifestResourceStream(resource);
            return embedded is null ? null : LoadFromStream(embedded);
        }

        [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "tModLoader dependencies are imported at runtime.")]
        private Assembly? FindTModLoaderDependency(string simpleName)
        {
            var libraries = Path.Combine(directory, "Libraries");
            if (!Directory.Exists(libraries))
                return null;

            var matches = Directory.EnumerateFiles(libraries, simpleName + ".dll", SearchOption.AllDirectories)
                .Where(path => !Path.GetRelativePath(libraries, path).Split(Path.DirectorySeparatorChar)
                    .Any(part => part is "Native" or "runtimes" or "BuildHost-netcore" or "BuildHost-net472"))
                .ToArray();
            return matches.Length switch
            {
                0 => null,
                1 => LoadFromAssemblyPath(matches[0]),
                _ => throw new InvalidOperationException($"Multiple copies of tModLoader dependency {simpleName}.")
            };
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
