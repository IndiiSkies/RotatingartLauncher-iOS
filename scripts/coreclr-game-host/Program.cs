using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Globalization;
using System.Reflection;
using RotatingArtLauncher;

if (args.Length == 3 && args[0] == "--game")
{
    CoreClrGameHost.InitializeInterop();
    try { return CoreClrGameHost.Run(args[1], (IntPtr)nuint.Parse(args[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture)); }
    catch (Exception error) { CoreClrGameHost.ReportEntryError(error); return -1; }
}

if (CultureInfo.GetCultureInfo("en-US").Name != "en-US") return -43;
try { RuntimeProbe.ThrowExpected(); return -44; }
catch (InvalidOperationException) { }
try
{
    typeof(RuntimeProbe).GetMethod(nameof(RuntimeProbe.ThrowExpected), BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null);
    return -45;
}
catch (TargetInvocationException error) when (error.InnerException is InvalidOperationException) { }
GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
CoreClrGameHost.InitializeInterop();
var heapBudget = CoreClrMemoryMonitor.HeapBudget();
if (heapBudget == 0 || (ulong)GC.GetGCMemoryInfo().TotalAvailableMemoryBytes > heapBudget) return -50;

var method = new DynamicMethod("CoreClrJitProof", typeof(int), [typeof(int), typeof(int)]);
var il = method.GetILGenerator();
var compiled = il.DefineLabel();
il.Emit(OpCodes.Call, typeof(RuntimeFeature).GetProperty(nameof(RuntimeFeature.IsDynamicCodeCompiled))!.GetMethod!);
il.Emit(OpCodes.Brtrue_S, compiled);
il.Emit(OpCodes.Ldc_I4_M1);
il.Emit(OpCodes.Ret);
il.MarkLabel(compiled);
il.Emit(OpCodes.Ldarg_0);
il.Emit(OpCodes.Ldarg_1);
il.Emit(OpCodes.Add);
il.Emit(OpCodes.Ret);
var proof = method.CreateDelegate<Func<int, int, int>>();
for (var index = 0; index < 32; index++)
{
    var extra = new DynamicMethod("CoreClrPageProof" + index, typeof(int), [typeof(int)]);
    var body = extra.GetILGenerator();
    body.Emit(OpCodes.Ldarg_0);
    body.Emit(OpCodes.Ldc_I4, index);
    body.Emit(OpCodes.Add);
    body.Emit(OpCodes.Ret);
    if (extra.CreateDelegate<Func<int, int>>()(42 - index) != 42) return -46;
}
GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
if (proof(20, 22) != 42) return -47;
if (args.Length == 2 && args[0] == "--legacy-cache-self-test")
{
    try { return LegacyCoreClrCompatibility.SmokeTest(args[1]); }
    catch (Exception error) { CoreClrGameHost.ReportEntryError(error); return -49; }
}
return 42;

internal static class RuntimeProbe
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void ThrowExpected() => throw new InvalidOperationException("RAL handled-exception proof");
}
