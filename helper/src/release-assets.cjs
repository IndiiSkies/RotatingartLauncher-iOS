// Maintainer-only: create reusable game-free assets on a Mac for all desktops.
const fs=require('node:fs/promises');
const path=require('node:path');
const os=require('node:os');
const {run}=require('./process.cjs');
const {assertGameFree,hash}=require('./pipeline.cjs');
const {archivePayload,readIpa}=require('./archive.cjs');
async function main() {
  if(process.platform!=='darwin') throw Error('Release IPA creation requires macOS/Xcode. Windows and Linux release jobs consume the Mac-produced runtime artifact.');
  const helper=path.resolve(__dirname,'..'),source=path.resolve(helper,'..');
  const temporary=await fs.mkdtemp(path.join(os.tmpdir(),'ather-release-'));
  try {
    const work=path.join(temporary,'source'),runtime=path.join(temporary,'runtime');
    await fs.cp(source,work,{recursive:true,filter:file=>!path.relative(source,file).split(path.sep).some(p=>['.git','.artifacts','bin','obj','helper','node_modules','dist'].includes(p))});
    const env={...process.env};delete env.RAL_TERRARIA_EXE;
    const options={cwd:work,env,log:text=>process.stdout.write(text)};
    await run('/bin/bash',[path.join(work,'scripts/build-ios.sh'),'ios-arm64','-p:EnableCodeSigning=false','-p:BuildIpa=false'],options);
    const appsRoot=path.join(work,'bin/Release/net10.0-ios/ios-arm64');
    const apps=(await fs.readdir(appsRoot,{withFileTypes:true})).filter(e=>e.isDirectory()&&e.name.endsWith('.app'));
    if(apps.length!==1) throw Error('Expected one device app');
    const payload=path.join(temporary,'Payload'),app=path.join(payload,apps[0].name);
    await fs.mkdir(payload);await fs.cp(path.join(appsRoot,apps[0].name),app,{recursive:true});
    await assertGameFree(app);
    await fs.rm(path.join(app,'_CodeSignature'),{recursive:true,force:true});await fs.rm(path.join(app,'embedded.mobileprovision'),{force:true});
    await fs.mkdir(runtime);
    await archivePayload(payload,path.join(runtime,'launcher.ipa'));
    const {bundleId}=await readIpa(path.join(runtime,'launcher.ipa'));
    await run('dotnet',['publish',path.join(work,'scripts/prepare-tmodloader/PrepareTModLoader.csproj'),'-c','Release','--self-contained','false','-p:UseAppHost=false','-o',path.join(runtime,'preparer')],options);
    const compatibility=await fs.readFile(path.join(work,'TModLoaderCompatibility.cs'),'utf8');
    const terrariaSha256=compatibility.match(/TerrariaHash\s*=\s*"([A-Fa-f0-9]{64})"/)?.[1];
    if(!terrariaSha256) throw Error('Missing compatibility hash');
    await fs.writeFile(path.join(runtime,'launcher-manifest.json'),JSON.stringify({schema:1,bundleId,gameContentInIpa:false,terrariaSha256,
      ipaSha256:await hash(path.join(runtime,'launcher.ipa')),preparerSha256:await hash(path.join(runtime,'preparer/PrepareTModLoader.dll'))},null,2));
    const output=path.join(helper,'runtime');
    await fs.rm(output,{recursive:true,force:true});await fs.cp(runtime,output,{recursive:true});
    console.log(`Game-free release assets ready: ${output}`);
  } finally {await fs.rm(temporary,{recursive:true,force:true});}
}
main().catch(error=>{console.error(error.message);process.exitCode=1;});
