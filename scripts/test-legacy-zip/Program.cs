using System.Reflection;
using System.IO.Compression;
using System.Security.Cryptography;
System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
var assembly=Assembly.LoadFrom(Path.GetFullPath(args[0]));var zipType=assembly.GetType("Ionic.Zip.ZipFile",true)!;
var payload=new byte[2_000_000];new Random(42).NextBytes(payload);
foreach(var serial in new[]{false,true}){
 dynamic zip=Activator.CreateInstance(zipType)!;
 try{
  if(serial)zip.ParallelDeflateThreshold=-1L;
  zip.AddEntry("World.wld",payload);zip.AddEntry("World.twld",new byte[]{1,2,3});
  using var output=new MemoryStream();zip.Save((Stream)output);output.Position=0;
  using var check=new ZipArchive(output,ZipArchiveMode.Read);using var input=check.GetEntry("World.wld")!.Open();using var restored=new MemoryStream();input.CopyTo(restored);
  if(!SHA256.HashData(payload).SequenceEqual(SHA256.HashData(restored.ToArray())))throw new Exception("Corrupt world backup");
  if(check.GetEntry("World.twld")!.Length!=3)throw new Exception("Companion backup missing");
 }finally{((IDisposable)zip).Dispose();}
}
var directory=Path.Combine(Path.GetTempPath(),"ral-zip-roundtrip-"+Guid.NewGuid());Directory.CreateDirectory(directory);
try{
 var world=Path.Combine(directory,"World.wld");var companion=Path.Combine(directory,"World.twld");var archive=Path.Combine(directory,"backup.zip");
 File.WriteAllBytes(world,payload);File.WriteAllBytes(companion,[4,5,6]);
 dynamic zip=Activator.CreateInstance(zipType,[archive,System.Text.Encoding.UTF8])!;
 try{zip.AddFile(world,"");zip.AddFile(companion,"");zip.Save();}finally{((IDisposable)zip).Dispose();}
 using var check=System.IO.Compression.ZipFile.OpenRead(archive);using var input=check.GetEntry("World.wld")!.Open();using var restored=new MemoryStream();input.CopyTo(restored);
 if(!SHA256.HashData(payload).SequenceEqual(SHA256.HashData(restored.ToArray())))throw new Exception("File-based backup corrupted");
 if(check.GetEntry("World.twld")!.Length!=3)throw new Exception("File-based companion missing");
}finally{Directory.Delete(directory,true);}
var read=assembly.GetType("Ionic.Zip.SharedUtilities",true)!.GetMethod("ReadWithRetry",BindingFlags.NonPublic|BindingFlags.Static)!;
try{read.Invoke(null,[new BrokenStream(),new byte[1],0,1,"fixture"]);throw new Exception("Read failure was swallowed");}
catch(TargetInvocationException e) when(e.InnerException is IOException io&&io.Message=="fixture read failure"){}
Console.WriteLine("PASS: legacy ZIP serial/parallel backups round-trip world and companion data; real read failures propagate");
sealed class BrokenStream:MemoryStream {public override int Read(byte[] b,int offset,int count)=>throw new IOException("fixture read failure");}
