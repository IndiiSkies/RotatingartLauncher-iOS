using LegacyDiagnostics;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

internal static partial class DesktopPatches
{
    public static void PrepareLegacyProbe(string source, string output)
    {
        if (File.Exists(output)) throw new IOException("Use a new output file.");
        using var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(source))!);
        using var game = AssemblyDefinition.ReadAssembly(source, new ReaderParameters { AssemblyResolver = resolver });
        var module = game.MainModule;
        var main = module.GetType("Terraria.Main");
        if (module.AssemblyReferences.Any(r => r.Name == "LegacyDiagnostics"))
            throw new InvalidDataException("Diagnostics already applied.");
        var frame = module.ImportReference(typeof(RenderTrace).GetMethod(nameof(RenderTrace.Frame))!);
        var suppressed = module.ImportReference(typeof(RenderTrace).GetMethod(nameof(RenderTrace.Suppressed))!);
        var pass = module.ImportReference(typeof(RenderTrace).GetMethod(nameof(RenderTrace.GenerationPass))!);
        var draw = main.Methods.Single(m => m.Name == "<RALOriginal>DoDraw" ||
            (m.Name == "DoDraw" && !main.Methods.Any(x => x.Name == "<RALOriginal>DoDraw")));
        Entry(draw, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, frame));
        var catches = 0;
        foreach (var method in module.GetTypes().Where(t => t == main || t.FullName == "Terraria.Lighting")
                     .SelectMany(t => t.Methods).Where(m => m.HasBody &&
                     (m.DeclaringType.FullName == "Terraria.Lighting" ||
                     (m.Name.Contains("DrawBackground") || m.Name.Contains("RenderBackground") ||
                      m.Name.Contains("RenderTiles") || m.Name.Contains("RenderWalls") || m.Name.Contains("DoDraw")))))
        {
            method.Body.SimplifyMacros();
            foreach (var handler in method.Body.ExceptionHandlers.Where(h => h.HandlerType == ExceptionHandlerType.Catch))
            {
                var first = handler.HandlerStart;
                var duplicate = Instruction.Create(OpCodes.Dup);
                var il = method.Body.GetILProcessor();
                il.InsertBefore(first, duplicate);
                il.InsertBefore(first, Instruction.Create(OpCodes.Ldstr, method.FullName));
                il.InsertBefore(first, Instruction.Create(OpCodes.Call, suppressed));
                foreach (var boundary in method.Body.ExceptionHandlers)
                {
                    if (boundary.TryEnd == first) boundary.TryEnd = duplicate;
                    if (boundary.HandlerEnd == first) boundary.HandlerEnd = duplicate;
                }
                handler.HandlerStart = duplicate;
                catches++;
            }
            method.Body.OptimizeMacros();
        }
        var timeLogger = module.GetType("Terraria.TimeLogger").Methods.Single(m => m.Name == "DrawException");
        Entry(timeLogger, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldstr, "TimeLogger.DrawException"), Instruction.Create(OpCodes.Call, suppressed));
        var passCalls = module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody)
            .SelectMany(m => m.Body.Instructions.Where(i => i.Operand is MethodReference r &&
                r.DeclaringType.Name == "GenPass" && r.Name == "Apply").Select(i => (Method: m, Call: i))).ToArray();
        if (passCalls.Length == 0) throw new InvalidDataException("No world-generation pass loop found.");
        foreach (var (method, call) in passCalls)
        {
            method.Body.SimplifyMacros();
            var reference = (MethodReference)call.Operand;
            var progress = new VariableDefinition(module.ImportReference(reference.Parameters.Single().ParameterType));
            method.Body.Variables.Add(progress); method.Body.InitLocals = true;
            var il = method.Body.GetILProcessor();
            il.InsertBefore(call, Instruction.Create(OpCodes.Stloc, progress));
            il.InsertBefore(call, Instruction.Create(OpCodes.Dup));
            il.InsertBefore(call, Instruction.Create(OpCodes.Call, pass));
            il.InsertBefore(call, Instruction.Create(OpCodes.Ldloc, progress));
            method.Body.OptimizeMacros();
        }
        Write(game, output);
        Console.WriteLine($"Installed read-only frame probes, {passCalls.Length} pass-loop probes and logging for {catches} suppressed drawing catches.");

        static void Entry(MethodDefinition method, params Instruction[] prefix)
        {
            method.Body.SimplifyMacros();
            var first = method.Body.Instructions[0];
            var il = method.Body.GetILProcessor();
            foreach (var instruction in prefix) il.InsertBefore(first, instruction);
            method.Body.OptimizeMacros();
        }
    }
}
