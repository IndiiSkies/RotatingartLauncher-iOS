// Runs inside the Linux x64 build container. No macOS binary is relabeled.
const fs=require('node:fs/promises');
const path=require('node:path');
const {run}=require('./process.cjs');
const {hash}=require('./pipeline.cjs');
async function main(){
  if(process.platform!=='linux'||process.arch!=='x64')throw Error('Use the supplied Linux amd64 build container.');
  const helper=path.resolve(__dirname,'..');
  const log=s=>process.stdout.write(s);
  const only=process.env.ATHER_ONLY_TARGET;
  if(only && !['linux-x64','win32-x64'].includes(only))throw Error('Invalid selected distribution target');
  for(const [target,rust,rid] of [['linux-x64','x86_64-unknown-linux-gnu','linux-x64'],['win32-x64','x86_64-pc-windows-gnu','win-x64']]){
    if(only && only!==target)continue;
    console.log(`Building native tools for ${target}…`);
    const resources=path.join(helper,'cross-resources',target),runtime=path.join(resources,'runtime');
    await fs.mkdir(runtime,{recursive:true});
    for(const file of ['launcher.ipa','launcher-manifest.json'])await fs.copyFile(path.join(helper,'runtime',file),path.join(runtime,file));
    await run('dotnet',['publish','../scripts/prepare-tmodloader/PrepareTModLoader.csproj','-c','Release','-r',rid,'--self-contained','true','-p:UseAppHost=true','-o',path.join(runtime,'preparer')],{cwd:helper,log});
    const host=target==='win32-x64'?'PrepareTModLoader.exe':'PrepareTModLoader';
    const manifest=JSON.parse(await fs.readFile(path.join(runtime,'launcher-manifest.json'),'utf8'));
    Object.assign(manifest,{preparerHost:host,preparerRuntimeId:rid,preparerHostSha256:await hash(path.join(runtime,'preparer',host)),preparerSha256:await hash(path.join(runtime,'preparer/PrepareTModLoader.dll'))});
    await fs.writeFile(path.join(runtime,'launcher-manifest.json'),JSON.stringify(manifest,null,2));
    await run('cargo',['build','--release','--locked','--target',rust,'--manifest-path','sideload/Cargo.toml'],{cwd:helper,log});
    const signer=target==='win32-x64'?'ather-sideload.exe':'ather-sideload';
    await fs.copyFile(path.join(helper,'sideload/target',rust,'release',signer),path.join(resources,signer));
    await fs.chmod(path.join(resources,signer),0o755);
    await run(process.execPath,[path.join(helper,'node_modules/electron-builder/out/cli/cli.js'),'--config','electron-builder.cjs',...(target==='win32-x64'?['--win','portable']:['--linux','AppImage']),'--x64'],{cwd:helper,env:{...process.env,ATHER_DIST_TARGET:target,ATHER_DIST_RESOURCES:resources},log});
    if(process.env.ATHER_ARTIFACT_OUTPUT){
      await fs.mkdir(process.env.ATHER_ARTIFACT_OUTPUT,{recursive:true});
      const suffix=target==='win32-x64'?'-portable.exe':'.AppImage';
      for(const file of await fs.readdir(path.join(helper,'dist')))if(file.endsWith(suffix)){
        const destination=path.join(process.env.ATHER_ARTIFACT_OUTPUT,file);
        await fs.copyFile(path.join(helper,'dist',file),destination);
        if(file.endsWith('.AppImage'))await fs.chmod(destination,0o755);
      }
    }
  }
}
main().catch(e=>{console.error(e);process.exitCode=1;});
