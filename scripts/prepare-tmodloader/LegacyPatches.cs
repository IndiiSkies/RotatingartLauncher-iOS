using System.Security.Cryptography;
using System.Text;
using LegacyTextureStreaming;
using Mono.Cecil;
using Mono.Cecil.Cil;
using RotatingArtLauncher;

internal static partial class DesktopPatches
{
    public static void PrepareLegacy(string source, string vanilla, string output, string[]? onHooks = null, bool profileSetup = false)
    {
        source = Path.GetFullPath(source);
        vanilla = Path.GetFullPath(vanilla);
        output = Path.GetFullPath(output);
        var loader = Path.Combine(source, "tModLoader.exe");
        using (var stream = File.OpenRead(loader))
        {
            if (Convert.ToHexString(SHA256.HashData(stream)) !=
                "036273C0344FA1953CFC6687B55E46ACB7C02849208A8ECA19969F66C577AEE1")
                throw new InvalidOperationException("Expected the official macOS tModLoader v0.11.8.11 executable.");
        }
        // Legacy patches its own pinned executable, not vanilla Terraria.exe.
        // Validate the dependency we actually patch rather than rejecting an
        // unrelated vanilla executable update. Content is copied and then
        // overlaid with the matching Legacy release's own assets below.
        var fnaPath = Path.Combine(vanilla, "FNA.dll");
        using (var stream = File.OpenRead(fnaPath))
        {
            if (Convert.ToHexString(SHA256.HashData(stream)) !=
                "46D201F59CE6C3827414B2C2C5141C218ACABDA605B02E564D73CA2EFB2A3171")
                throw new InvalidOperationException("Legacy requires the supported macOS Steam FNA.dll. The installed FNA version is unsupported.");
        }
        if (!Directory.Exists(Path.Combine(vanilla, "Content")))
            throw new InvalidOperationException("The macOS Steam Terraria Content folder is required for Legacy.");
        if (Directory.Exists(output) || File.Exists(output) ||
            new[] { source, vanilla }.Any(root => Path.GetRelativePath(root, output).Split(Path.DirectorySeparatorChar)[0] != ".."))
            throw new IOException("Use a new output folder outside both installations.");

        var staging = output + "." + Guid.NewGuid().ToString("N") + ".partial";
        Directory.CreateDirectory(staging);
        try
        {
            CopyContent(Path.Combine(vanilla, "Content"), Path.Combine(staging, "Content"));
            CopyContent(Path.Combine(source, "Content"), Path.Combine(staging, "Content"));
            PatchLegacy(loader, Path.Combine(vanilla, "FNA.dll"), staging, onHooks, profileSetup);
            var textureHelper = typeof(RawTextureLoader).Assembly.Location;
            File.Copy(textureHelper, Path.Combine(staging, Path.GetFileName(textureHelper)));
            File.WriteAllText(Path.Combine(staging, TModLoaderCompatibility.ProfileFile), TModLoaderCompatibility.LegacyProfile);
            Directory.Move(staging, output);
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
        Console.WriteLine($"Prepared {output}");
    }

    private static void CopyContent(string source, string target)
    {
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination, overwrite: true);
        }
    }

    private static void PatchLegacy(string source, string fna, string output, string[]? onHooks, bool profileSetup)
    {
        using var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(source)!);
        resolver.AddSearchDirectory(output);
        using var game = AssemblyDefinition.ReadAssembly(source, new ReaderParameters { AssemblyResolver = resolver });
        var module = game.MainModule;
        MethodDefinition Method(string type, string name) =>
            module.GetType(type).Methods.Single(method => method.Name == name);
        void Disable(string type, string name) => Rewrite(Method(type, name), Instruction.Create(OpCodes.Ret));

        // Avoid the Mono desktop assembly resolver and use the launcher's game context.
        // The legacy ZIP library uses IBM437 for archive filenames.
        var codePages = module.ImportReference(typeof(CodePagesEncodingProvider).GetProperty(nameof(CodePagesEncodingProvider.Instance))!.GetMethod!);
        var registerEncoding = module.ImportReference(typeof(Encoding).GetMethod(nameof(Encoding.RegisterProvider))!);
        Rewrite(module.EntryPoint, Instruction.Create(OpCodes.Call, codePages), Instruction.Create(OpCodes.Call, registerEncoding),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldc_I4_1),
            Instruction.Create(OpCodes.Call, Method("Terraria.Program", "LaunchGame")), Instruction.Create(OpCodes.Ret));
        PatchLegacyTileBuffers(module, fna);
        PatchLegacyTextureDispatch(module);
        PatchLegacyDeferredTextures(module);
        PatchArchiveReads(module);
        PatchLegacyWebLinks(module);
        PatchLegacyModAssemblyLoading(module);
        PatchLegacyFargoLoading(module);
        if (profileSetup)
            PatchLegacySetupMemoryProfile(module);
        PatchLegacySoundDecoding(module);
        Disable("Terraria.ModLoader.Core.LoggingHooks", "Init");
        Disable("Terraria.ModLoader.Core.LogArchiver", "ArchiveLogs");
        // The desktop exception lives in WindowsBase. Localization only needs the format-error category.
        var formatException = module.ImportReference(typeof(FormatException));
        foreach (var method in module.GetTypes().SelectMany(type => type.Methods).Where(method => method.HasBody))
        {
            foreach (var handler in method.Body.ExceptionHandlers.Where(handler =>
                         handler.CatchType?.FullName == "System.IO.FileFormatException"))
                handler.CatchType = formatException;
            foreach (var instruction in method.Body.Instructions)
            {
                if (instruction.Operand is MethodReference reference &&
                    reference.DeclaringType.FullName == "System.IO.FileFormatException")
                {
                    var replacement = new MethodReference(reference.Name, reference.ReturnType, formatException)
                    {
                        HasThis = reference.HasThis
                    };
                    foreach (var parameter in reference.Parameters)
                        replacement.Parameters.Add(new ParameterDefinition(parameter.ParameterType));
                    instruction.Operand = replacement;
                }
            }
        }
        Disable("Terraria.Program", "InitializeConsoleOutput");
        Disable("Terraria.Main", "CheckBunny");
        // Import compiled mods through Files. The desktop compiler requires a separate .NET Framework installation.
        const string modCompiler = "Terraria.ModLoader.Core.ModCompile";
        Rewrite(Method(modCompiler, "get_DeveloperMode"), Instruction.Create(OpCodes.Ldc_I4_0), Instruction.Create(OpCodes.Ret));
        Rewrite(Method(modCompiler, "FindModSources"), Instruction.Create(OpCodes.Ldc_I4_0),
            Instruction.Create(OpCodes.Newarr, module.TypeSystem.String), Instruction.Create(OpCodes.Ret));
        Disable("Terraria.Program", "ForceJITOnMethod");
        Rewrite(Method("Terraria.Program", "DisplayException"), Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Throw));
        var framework = Method("Terraria.ModLoader.FrameworkVersion", ".cctor");
        var runtimeKind = framework.DeclaringType.Fields.Single(field => field.Name == "Framework");
        var runtimeVersion = framework.DeclaringType.Fields.Single(field => field.Name == "Version");
        Rewrite(framework, Instruction.Create(OpCodes.Ldc_I4_1), Instruction.Create(OpCodes.Stsfld, runtimeKind),
            Instruction.Create(OpCodes.Call, module.ImportReference(typeof(Environment).GetProperty(nameof(Environment.Version))!.GetMethod!)),
            Instruction.Create(OpCodes.Stsfld, runtimeVersion), Instruction.Create(OpCodes.Ret));
        var loaded = module.GetType("Terraria.Program").Fields.Single(field => field.Name == "LoadedEverything");
        Rewrite(Method("Terraria.Program", "StartForceLoad"), Instruction.Create(OpCodes.Ldc_I4_1),
            Instruction.Create(OpCodes.Stsfld, loaded), Instruction.Create(OpCodes.Ret));

        // The preparation tool verifies the local Steam game. iOS runs in offline mode.
        var social = Method("Terraria.Social.SocialAPI", "Initialize");
        var list = (MethodReference)social.Body.Instructions[0].Operand;
        var modules = (FieldReference)social.Body.Instructions[1].Operand;
        var mode = social.DeclaringType.Fields.Single(field => field.Name == "_mode");
        Rewrite(social, Instruction.Create(OpCodes.Newobj, list), Instruction.Create(OpCodes.Stsfld, modules),
            Instruction.Create(OpCodes.Ldc_I4_0), Instruction.Create(OpCodes.Stsfld, mode), Instruction.Create(OpCodes.Ret));

        var getLogger = Method("Terraria.ModLoader.Logging", "get_Terraria");
        var fatal = (MethodReference)Method("Terraria.Program", "LaunchGame_").Body.Instructions
            .Single(instruction => instruction.Operand is MethodReference reference && reference.Name == "Fatal").Operand;
        var logError = new MethodReference("Error", fatal.ReturnType, fatal.DeclaringType) { HasThis = true };
        foreach (var parameter in fatal.Parameters)
            logError.Parameters.Add(new ParameterDefinition(parameter.ParameterType));

        // The desktop fallbacks can mute audio without reporting the exception.
        LogLegacyAudioFailure(Method("Terraria.Main", "LoadContent"), 0x154, getLogger, logError,
            "Legacy audio initialization failed");
        var updateAudio = Method("Terraria.Main", "UpdateAudio");
        var reported = new FieldDefinition("ralAudioErrorReported", FieldAttributes.Private | FieldAttributes.Static, module.TypeSystem.Boolean);
        updateAudio.DeclaringType.Fields.Add(reported);
        LogLegacyAudioFailure(updateAudio, 0x15f4, getLogger, logError, "Legacy audio playback failed", reported);

        PatchLegacyBackspace(Method("Terraria.Main", "GetInputText"));

        var quitGame = Method("Terraria.Main", "QuitGame");
        // FNA disposes its own SDL3 window after Game.Exit returns from the run loop.
        foreach (var instruction in quitGame.Body.Instructions.Where(instruction => instruction.Offset is >= 0x11 and < 0x21))
            Nop(instruction);

        var content = Method("Terraria.Main", "PostSocialInitialize");
        content.Body.Instructions[0].Operand = "Content";
        var initializeManagers = content.Body.Instructions.Single(instruction => instruction.Offset == 0xf5);
        foreach (var instruction in content.Body.Instructions.Where(i => i.Offset >= 0x06 && i.Offset < 0xf5))
            Nop(instruction);
        var jump = content.Body.Instructions[2];
        jump.OpCode = OpCodes.Br;
        jump.Operand = initializeManagers;

        // Keep per-mod estimates, but omit the desktop process-memory probe and its UI.
        var memoryTracking = Method("Terraria.ModLoader.Core.MemoryTracking", "Finish");
        var memoryProbe = memoryTracking.Body.Instructions.Single(instruction => instruction.Offset == 0x98);
        memoryProbe.OpCode = OpCodes.Ret;
        memoryProbe.Operand = null;
        Disable("Terraria.ModLoader.UI.UIMemoryBar", "RecalculateMemory");
        Disable("Terraria.ModLoader.UI.UIMemoryBar", "DrawSelf");

        var mapTarget = Method("Terraria.Main", "checkMap").Body.Instructions.Single(instruction => instruction.Offset == 0x8e);
        // The world map renders 2D sprites with depth testing disabled.
        mapTarget.OpCode = OpCodes.Ldc_I4_0;
        FitWorldMapTargets(module);

        var captureTick = module.GetType("Terraria.Main").Methods.Where(method => method.HasBody)
            .SelectMany(method => method.Body.Instructions)
            .Single(instruction => instruction.Operand is MethodReference called &&
                called.FullName.Contains("CaptureManager::DrawTick", StringComparison.Ordinal));
        Nop(captureTick.Previous);
        Nop(captureTick);

        foreach (var resource in module.Resources.OfType<EmbeddedResource>())
        {
            if (!resource.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                resource.Name != Path.GetFileName(resource.Name) ||
                resource.Name == "System.ValueTuple.dll")
                continue;
            using var stream = resource.GetResourceStream();
            using var file = File.Create(Path.Combine(output, resource.Name));
            stream.CopyTo(file);
        }

        var jsonPath = Path.Combine(output, "Newtonsoft.Json.dll");
        using (var json = AssemblyDefinition.ReadAssembly(jsonPath, new ReaderParameters { InMemory = true }))
        {
            var reflector = json.MainModule.GetType("Newtonsoft.Json.Serialization.JsonTypeReflector");
            var canEmit = reflector.Methods.Single(method => method.Name == "get_DynamicCodeGeneration");
            var delegateFactory = reflector.Methods.Single(method => method.Name == "get_ReflectionDelegateFactory");
            var lateBound = json.MainModule.GetType("Newtonsoft.Json.Utilities.LateBoundReflectionDelegateFactory")
                .Methods.Single(method => method.Name == "get_Instance");
            Rewrite(canEmit, Instruction.Create(OpCodes.Ldc_I4_0), Instruction.Create(OpCodes.Ret));
            Rewrite(delegateFactory, Instruction.Create(OpCodes.Call, lateBound), Instruction.Create(OpCodes.Ret));
            Write(json, jsonPath);
        }
        var loggerPath = Path.Combine(output, "log4net.dll");
        using (var logger = AssemblyDefinition.ReadAssembly(loggerPath, new ReaderParameters { InMemory = true }))
        {
            var readSettings = logger.MainModule.GetType("log4net.Util.SystemInfo").Methods.Single(method => method.Name == "GetAppSetting");
            Rewrite(readSettings, Instruction.Create(OpCodes.Ldnull), Instruction.Create(OpCodes.Ret));
            Write(logger, loggerPath);
        }
        var detourPath = Path.Combine(output, "MonoMod.RuntimeDetour.dll");
        var detourStage = detourPath + ".patched";
        RejectRuntimeDetours(detourPath, detourStage, legacy: true);
        File.Move(detourStage, detourPath, overwrite: true);
        using var reLogic = AssemblyDefinition.ReadAssembly(Path.Combine(output, "ReLogic.dll"));
        PatchFna(fna, reLogic, Path.Combine(output, "FNA.dll"), legacy: true);
        PatchLegacyDisplay(module);
        PatchLegacyMenuPresentation(module);
        PatchManagedOnHooks(module, output, onHooks ?? ["*"]);
        Write(game, Path.Combine(output, TModLoaderCompatibility.LegacyExecutable));
    }
    private static void PatchLegacyBackspace(MethodDefinition input)
    {
        var module = input.Module;
        var body = input.Body;
        var il = body.GetILProcessor();
        Instruction At(int offset) => body.Instructions.Single(instruction => instruction.Offset == offset);
        var sawBackspace = new VariableDefinition(module.TypeSystem.Boolean);
        body.Variables.Add(sawBackspace);
        body.InitLocals = true;
        var key = body.Variables[9];
        var text = body.Variables[0];
        var pending = body.Variables[1];
        var checkOtherKeys = At(0x020d);
        var nextEvent = At(0x023e);
        var afterKeyboardState = At(0x026f);
        var finish = At(0x037e);
        var concat = (MethodReference)At(0x0255).Operand;
        var length = module.ImportReference(typeof(string).GetProperty(nameof(string.Length))!.GetMethod!);
        var substring = module.ImportReference(typeof(string).GetMethod(nameof(string.Substring), [typeof(int), typeof(int)])!);
        var markDeleted = Instruction.Create(OpCodes.Ldc_I4_1);

        // A software Backspace can arrive as down and up before the next poll.
        foreach (var instruction in new[]
        {
            Instruction.Create(OpCodes.Ldloc, key), Instruction.Create(OpCodes.Ldc_I4_8),
            Instruction.Create(OpCodes.Bne_Un, checkOtherKeys),
            Instruction.Create(OpCodes.Ldloc, text), Instruction.Create(OpCodes.Ldloc, pending),
            Instruction.Create(OpCodes.Call, concat), Instruction.Create(OpCodes.Stloc, text),
            Instruction.Create(OpCodes.Ldstr, ""), Instruction.Create(OpCodes.Stloc, pending),
            Instruction.Create(OpCodes.Ldloc, text), Instruction.Create(OpCodes.Callvirt, length),
            Instruction.Create(OpCodes.Brfalse, markDeleted),
            Instruction.Create(OpCodes.Ldloc, text), Instruction.Create(OpCodes.Ldc_I4_0),
            Instruction.Create(OpCodes.Ldloc, text), Instruction.Create(OpCodes.Callvirt, length),
            Instruction.Create(OpCodes.Ldc_I4_1), Instruction.Create(OpCodes.Sub),
            Instruction.Create(OpCodes.Callvirt, substring), Instruction.Create(OpCodes.Stloc, text),
            markDeleted, Instruction.Create(OpCodes.Stloc, sawBackspace), Instruction.Create(OpCodes.Br, nextEvent)
        })
            il.InsertBefore(checkOtherKeys, instruction);

        // Keep the polled-key fallback, but do not delete twice for the same event.
        il.InsertBefore(afterKeyboardState, Instruction.Create(OpCodes.Ldloc, sawBackspace));
        il.InsertBefore(afterKeyboardState, Instruction.Create(OpCodes.Brtrue, finish));
        At(0x01f7).OpCode = OpCodes.Br;
        At(0x024b).OpCode = OpCodes.Blt;
    }

    private static void PatchLegacyTextureDispatch(ModuleDefinition module)
    {
        var loader = module.GetType("Terraria.ModLoader.ModLoader");
        var locker = module.GetType("Terraria.ModLoader.Engine.GLCallLocker");
        var initialize = locker.Methods.Single(method => method.Name == "Init");
        var stop = initialize.Body.Instructions.Single(instruction => instruction.Offset == 0x0f);
        stop.OpCode = OpCodes.Ret;
        stop.Operand = null;
        foreach (var instruction in initialize.Body.Instructions.SkipWhile(instruction => instruction != stop).Skip(1).ToArray())
            initialize.Body.GetILProcessor().Remove(instruction);
        Rewrite(loader.Methods.Single(method => method.Name == "EngineInit"),
            Instruction.Create(OpCodes.Call, initialize), Instruction.Create(OpCodes.Ret));

        // Mod loading runs on a worker. Use the game's frame-pumped queue to
        // upload textures on the graphics thread with either SDL3 renderer.
        var fallback = module.GetType("Terraria.ModLoader.Engine.FallbackSyncContext");
        var update = fallback.Methods.Single(method => method.Name == "Update");
        var context = fallback.NestedTypes.Single(type => type.Name == "SyncContext");
        context.IsNestedAssembly = true;
        var actions = context.Fields.Single(field => field.Name == "actions");
        actions.IsAssembly = true;
        var enqueue = (MethodReference)context.Methods.Single(method => method.Name == "Post").Body.Instructions
            .Single(instruction => instruction.Operand is MethodReference called && called.Name == "Enqueue").Operand;
        var contextField = fallback.Fields.Single(field => field.Name == "ctx");
        update.Body.Instructions[0].OpCode = OpCodes.Ldsfld;
        update.Body.Instructions[0].Operand = contextField;
        Rewrite(locker.Methods.Single(method => method.Name == "RunGLActions"),
            Instruction.Create(OpCodes.Call, update), Instruction.Create(OpCodes.Ret));

        var dispatch = locker.Methods.Single(method => method.Name == "InvokeAsync");
        var instructions = dispatch.Body.Instructions;
        var worker = instructions.Single(instruction => instruction.Offset == 0x4b);
        var callback = (MethodReference)instructions.Single(instruction => instruction.OpCode == OpCodes.Ldftn).Operand;
        var actionConstructor = (MethodReference)instructions.Single(instruction => instruction.Offset == 0xaa).Operand;
        var taskGetter = (MethodReference)instructions.Single(instruction => instruction.Offset == 0x45).Operand;
        var completionSource = (FieldReference)instructions.Single(instruction => instruction.Offset == 0x40).Operand;
        dispatch.Body.ExceptionHandlers.Clear();
        var il = dispatch.Body.GetILProcessor();
        foreach (var instruction in instructions.SkipWhile(instruction => instruction != worker).Skip(1).ToArray())
            il.Remove(instruction);
        worker.OpCode = OpCodes.Ldsfld;
        worker.Operand = actions;
        foreach (var instruction in new[]
        {
            Instruction.Create(OpCodes.Ldloc_0), Instruction.Create(OpCodes.Ldftn, callback),
            Instruction.Create(OpCodes.Newobj, actionConstructor), Instruction.Create(OpCodes.Callvirt, enqueue),
            Instruction.Create(OpCodes.Ldloc_0), Instruction.Create(OpCodes.Ldfld, completionSource),
            Instruction.Create(OpCodes.Callvirt, taskGetter), Instruction.Create(OpCodes.Ret)
        })
            il.Append(instruction);

        var rawTexture = module.GetType("Terraria.ModLoader.IO.ImageIO").Methods
            .Single(method => method.Name == "RawToTexture2DAsync");
        var textureType = ((GenericInstanceType)rawTexture.ReturnType).GenericArguments[0];
        var upload = new GenericInstanceMethod(dispatch);
        upload.GenericArguments.Add(textureType);
        var load = new GenericInstanceMethod(module.ImportReference(typeof(RawTextureLoader).GetMethod(nameof(RawTextureLoader.Load))!));
        load.GenericArguments.Add(textureType);
        var dispatchDelegate = new GenericInstanceType(module.ImportReference(typeof(Func<,>)));
        var textureCallback = new GenericInstanceType(module.ImportReference(typeof(Func<>)));
        textureCallback.GenericArguments.Add(textureType);
        dispatchDelegate.GenericArguments.Add(textureCallback);
        dispatchDelegate.GenericArguments.Add(rawTexture.ReturnType);
        var constructor = new MethodReference(".ctor", module.TypeSystem.Void, dispatchDelegate) { HasThis = true };
        constructor.Parameters.Add(new ParameterDefinition(module.TypeSystem.Object));
        constructor.Parameters.Add(new ParameterDefinition(module.TypeSystem.IntPtr));
        Rewrite(rawTexture,
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1),
            Instruction.Create(OpCodes.Ldnull), Instruction.Create(OpCodes.Ldftn, upload),
            Instruction.Create(OpCodes.Newobj, constructor), Instruction.Create(OpCodes.Call, load),
            Instruction.Create(OpCodes.Ret));
    }

    private static void PatchLegacySoundDecoding(ModuleDefinition module)
    {
        var load = module.GetType("Terraria.ModLoader.Mod").Methods.Single(method => method.Name == "LoadSound");
        Instruction At(int offset) => load.Body.Instructions.Single(instruction => instruction.Offset == offset);
        var totalSamples = (MethodReference)At(0x97).Operand;
        var channels = (MethodReference)At(0xa0).Operand;
        var read = (MethodReference)At(0xc4).Operand;
        var store = (VariableDefinition)At(0xad).Operand;
        var callbackType = module.ImportReference(typeof(Func<float[], int, int, int>));
        var callback = new MethodReference(".ctor", module.TypeSystem.Void, callbackType) { HasThis = true };
        callback.Parameters.Add(new ParameterDefinition(module.TypeSystem.Object));
        callback.Parameters.Add(new ParameterDefinition(module.TypeSystem.IntPtr));
        var decode = module.ImportReference(typeof(LegacyAudio).GetMethod(nameof(LegacyAudio.DecodeVorbis))!);

        var start = At(0x96);
        var end = At(0xd3);
        var il = load.Body.GetILProcessor();
        for (var instruction = start; instruction != end; instruction = instruction.Next)
            Nop(instruction);
        foreach (var instruction in new[]
        {
            Instruction.Create(OpCodes.Ldloc_3), Instruction.Create(OpCodes.Callvirt, totalSamples),
            Instruction.Create(OpCodes.Ldloc_3), Instruction.Create(OpCodes.Callvirt, channels),
            Instruction.Create(OpCodes.Ldloc_3), Instruction.Create(OpCodes.Ldftn, read),
            Instruction.Create(OpCodes.Newobj, callback), Instruction.Create(OpCodes.Call, decode),
            Instruction.Create(OpCodes.Stloc, store)
        })
            il.InsertBefore(end, instruction);
    }

    private static void PatchLegacyModAssemblyLoading(ModuleDefinition module)
    {
        var settings = module.GetType("Terraria.ModLoader.Config.ConfigManager").Fields
            .Single(field => field.Name == "serializerSettings");
        var loadedMod = module.GetType("Terraria.ModLoader.Core.AssemblyManager").NestedTypes
            .Single(type => type.Name == "LoadedMod");
        var loadAssembly = loadedMod.Methods.Single(method => method.Name == "LoadAssembly");
        var load = loadAssembly.Body.Instructions.Single(instruction => instruction.Operand is MethodReference method &&
            method.FullName == "System.Reflection.Assembly System.Reflection.Assembly::Load(System.Byte[],System.Byte[])");
        var il = loadAssembly.Body.GetILProcessor();
        il.InsertBefore(load, Instruction.Create(OpCodes.Ldtoken, settings.FieldType));
        il.InsertBefore(load, Instruction.Create(OpCodes.Call,
            module.ImportReference(typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!)));
        load.Operand = module.ImportReference(typeof(LegacyModAssemblyLoader).GetMethod(nameof(LegacyModAssemblyLoader.Load))!);
    }

    private static void PatchLegacyWebLinks(ModuleDefinition module)
    {
        var drawMenu = module.GetType("Terraria.Main").Methods.Single(method => method.Name == "DrawMenu");
        var start = drawMenu.Body.Instructions.Single(instruction => instruction.OpCode == OpCodes.Call &&
            instruction.Operand is MethodReference method &&
            method.FullName == "System.Diagnostics.Process System.Diagnostics.Process::Start(System.String)");
        if (start.Next.OpCode != OpCodes.Pop)
            throw new InvalidOperationException("Unexpected return value use in the Legacy menu link.");

        start.Operand = module.ImportReference(typeof(LegacyPlatform).GetMethod(nameof(LegacyPlatform.OpenWebLink))!);
        start.Next.OpCode = OpCodes.Nop;
    }

    private static void PatchArchiveReads(ModuleDefinition module)
    {
        var archive = module.GetType("Terraria.ModLoader.Core.TmodFile");
        var getStream = archive.Methods.Single(method => method.Name == "GetStream" &&
            method.Parameters[0].ParameterType.Name == "FileEntry");
        var inflate = getStream.Body.Instructions.Single(instruction =>
            instruction.OpCode == OpCodes.Newobj && instruction.Operand is MethodReference constructor &&
            constructor.DeclaringType.FullName == "Ionic.Zlib.DeflateStream");
        Nop(inflate.Previous);
        inflate.Operand = module.ImportReference(typeof(ArchiveInflateStream).GetConstructor([typeof(Stream)])!);

        // Keep the normal cache for custom mod data. The active mod already holds
        // its archive open and assembly/debug entries are available from disk.
        var cache = archive.Methods.Single(method => method.Name == "CacheFiles");
        var read = cache.Body.Instructions.Single(instruction =>
            instruction.Operand is MethodReference method && method.Name == "ReadBytes");
        var shouldRead = read.Previous.Previous.Previous.Previous;
        var skip = cache.Body.Instructions.Single(instruction => instruction.Offset == 0x4a);
        var getName = (MethodReference)cache.Body.Instructions.Single(instruction => instruction.Offset == 0x3e).Operand;
        var endsWith = module.ImportReference(typeof(string).GetMethod(nameof(string.EndsWith), [typeof(string), typeof(StringComparison)])!);
        var il = cache.Body.GetILProcessor();
        var filter = Instruction.Create(OpCodes.Ldloc_2);
        foreach (var branch in cache.Body.Instructions.Where(instruction => instruction.Operand == shouldRead).ToArray())
            branch.Operand = filter;
        il.InsertBefore(shouldRead, filter);
        foreach (var instruction in new[]
        {
            Instruction.Create(OpCodes.Callvirt, getName), Instruction.Create(OpCodes.Ldstr, ".dll"),
            Instruction.Create(OpCodes.Ldc_I4, (int)StringComparison.OrdinalIgnoreCase),
            Instruction.Create(OpCodes.Callvirt, endsWith), Instruction.Create(OpCodes.Brtrue, skip),
            Instruction.Create(OpCodes.Ldloc_2), Instruction.Create(OpCodes.Callvirt, getName),
            Instruction.Create(OpCodes.Ldstr, ".pdb"), Instruction.Create(OpCodes.Ldc_I4, (int)StringComparison.OrdinalIgnoreCase),
            Instruction.Create(OpCodes.Callvirt, endsWith), Instruction.Create(OpCodes.Brtrue, skip)
        })
            il.InsertBefore(shouldRead, instruction);
        // The added instructions can move original short branches out of range.
        foreach (var instruction in cache.Body.Instructions)
        {
            if (instruction.OpCode == OpCodes.Br_S) instruction.OpCode = OpCodes.Br;
            if (instruction.OpCode == OpCodes.Brfalse_S) instruction.OpCode = OpCodes.Brfalse;
            if (instruction.OpCode == OpCodes.Bgt_S) instruction.OpCode = OpCodes.Bgt;
            if (instruction.OpCode == OpCodes.Blt_S) instruction.OpCode = OpCodes.Blt;
        }
    }

    private static void LogLegacyAudioFailure(MethodDefinition method, int offset, MethodReference getLogger,
        MethodReference logError, string message, FieldDefinition? reported = null)
    {
        var handler = method.Body.ExceptionHandlers.Single(handler => handler.HandlerStart.Offset == offset);
        var exception = new VariableDefinition(method.Module.ImportReference(typeof(Exception)));
        method.Body.Variables.Add(exception);
        var store = handler.HandlerStart;
        var fallback = store.Next;
        store.OpCode = OpCodes.Stloc;
        store.Operand = exception;
        var il = method.Body.GetILProcessor();
        if (reported is not null)
        {
            il.InsertBefore(fallback, Instruction.Create(OpCodes.Ldsfld, reported));
            il.InsertBefore(fallback, Instruction.Create(OpCodes.Brtrue, fallback));
            il.InsertBefore(fallback, Instruction.Create(OpCodes.Ldc_I4_1));
            il.InsertBefore(fallback, Instruction.Create(OpCodes.Stsfld, reported));
        }
        il.InsertBefore(fallback, Instruction.Create(OpCodes.Call, getLogger));
        il.InsertBefore(fallback, Instruction.Create(OpCodes.Ldstr, message));
        il.InsertBefore(fallback, Instruction.Create(OpCodes.Ldloc, exception));
        il.InsertBefore(fallback, Instruction.Create(OpCodes.Callvirt, logError));
    }

}
