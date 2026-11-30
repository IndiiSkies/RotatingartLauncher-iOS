using LegacyHDR;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

internal static partial class DesktopPatches
{
    public static void PrepareLegacyHdr(string source,string dependencies,string output)
    {
        if(File.Exists(output))throw new IOException("Use a new output file.");
        using var resolver=new DefaultAssemblyResolver();resolver.AddSearchDirectory(Path.GetFullPath(dependencies));
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(source))!);
        using var game=AssemblyDefinition.ReadAssembly(source,new ReaderParameters{AssemblyResolver=resolver});
        var module=game.MainModule;var main=module.GetType("Terraria.Main");var lighting=module.GetType("Terraria.Lighting");
        if(lighting.Methods.Any(m=>m.Name=="RALCopyHDRLight"))throw new InvalidDataException("HDR already applied.");
        var states=lighting.Fields.Single(f=>f.Name=="states");
        var stateType=((ArrayType)((ArrayType)states.FieldType).ElementType).ElementType.Resolve();
        var copy=new MethodDefinition("RALCopyHDRLight",MethodAttributes.Public|MethodAttributes.Static,module.TypeSystem.Void);
        copy.Parameters.Add(new ParameterDefinition(new ArrayType(module.TypeSystem.Single)));
        for(var i=0;i<4;i++)copy.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));
        copy.Parameters.Add(new ParameterDefinition(module.TypeSystem.Single));
        lighting.Methods.Add(copy);copy.Body.InitLocals=true;
        var x=new VariableDefinition(module.TypeSystem.Int32);var y=new VariableDefinition(module.TypeSystem.Int32);
        var cell=new VariableDefinition(module.ImportReference(stateType));var offset=new VariableDefinition(module.TypeSystem.Int32);
        foreach(var local in new[]{x,y,cell,offset})copy.Body.Variables.Add(local);
        var il=copy.Body.GetILProcessor();var testY=Instruction.Create(OpCodes.Ldloc,y);var testX=Instruction.Create(OpCodes.Ldloc,x);
        var outer=Instruction.Create(OpCodes.Ldc_I4_0);var inner=Instruction.Create(OpCodes.Ldsfld,states);
        void Emit(OpCode op)=>il.Append(Instruction.Create(op));
        void Arg(int index)=>il.Append(Instruction.Create(OpCodes.Ldarg,copy.Parameters[index]));
        void Load(VariableDefinition v)=>il.Append(Instruction.Create(OpCodes.Ldloc,v));
        void Store(VariableDefinition v)=>il.Append(Instruction.Create(OpCodes.Stloc,v));
        Emit(OpCodes.Ldc_I4_0);Store(y);il.Append(Instruction.Create(OpCodes.Br,testY));
        il.Append(outer);Store(x);il.Append(Instruction.Create(OpCodes.Br,testX));
        il.Append(inner);Load(x);Arg(1);Emit(OpCodes.Add);Emit(OpCodes.Ldelem_Ref);
        Load(y);Arg(2);Emit(OpCodes.Add);Emit(OpCodes.Ldelem_Ref);Store(cell);
        Load(y);Arg(3);Emit(OpCodes.Mul);Load(x);Emit(OpCodes.Add);Emit(OpCodes.Ldc_I4_4);Emit(OpCodes.Mul);Store(offset);
        for(var channel=0;channel<4;channel++)
        {
            Arg(0);Load(offset);il.Append(Instruction.Create(OpCodes.Ldc_I4,channel));Emit(OpCodes.Add);
            if(channel<3)
            {
                Load(cell);il.Append(Instruction.Create(OpCodes.Ldfld,stateType.Fields.Single(f=>f.Name==new[]{"r","g","b"}[channel])));
                Arg(5);Emit(OpCodes.Mul);
            }
            else il.Append(Instruction.Create(OpCodes.Ldc_R4,1f));
            Emit(OpCodes.Stelem_R4);
        }
        Load(x);Emit(OpCodes.Ldc_I4_1);Emit(OpCodes.Add);Store(x);
        il.Append(testX);Arg(3);il.Append(Instruction.Create(OpCodes.Blt,inner));
        Load(y);Emit(OpCodes.Ldc_I4_1);Emit(OpCodes.Add);Store(y);
        il.Append(testY);Arg(4);il.Append(Instruction.Create(OpCodes.Blt,outer));Emit(OpCodes.Ret);copy.Body.OptimizeMacros();
        var before=module.ImportReference(typeof(HdrLighting).GetMethod(nameof(HdrLighting.BeforeInterface))!);
        // Enter the public hook wrapper once, so modded interface callbacks remain SDR too.
        var ui=main.Methods.Single(m=>m.Name=="DrawInterface");ui.Body.SimplifyMacros();
        var entry=ui.Body.Instructions[0];var uiIL=ui.Body.GetILProcessor();
        uiIL.InsertBefore(entry,Instruction.Create(OpCodes.Ldarg_0));uiIL.InsertBefore(entry,Instruction.Create(OpCodes.Call,before));
        ui.Body.OptimizeMacros();Write(game,output);
        Console.WriteLine("Prepared raw floating-point HDR light-grid transfer before the interface; original hook wrapper retained.");
    }
}
