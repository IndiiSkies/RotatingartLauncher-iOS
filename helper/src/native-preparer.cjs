const fs=require('node:fs/promises');
const path=require('node:path');
const {run}=require('./process.cjs');
const {hash}=require('./pipeline.cjs');
async function main() {
  const helper=path.resolve(__dirname,'..'),runtime=path.join(helper,'runtime');
  const platform={darwin:'osx',win32:'win',linux:'linux'}[process.platform];
  if(!platform || !['x64','arm64'].includes(process.arch)) throw Error('Unsupported desktop build target');
  const host=process.platform==='win32'?'PrepareTModLoader.exe':'PrepareTModLoader';
  const output=path.join(helper,'runtime-native-partial');
  try {
    await fs.rm(output,{recursive:true,force:true});
    await run('dotnet',['publish',path.resolve(helper,'../scripts/prepare-tmodloader/PrepareTModLoader.csproj'),'-c','Release',
      '-r',`${platform}-${process.arch}`,'--self-contained','true','-p:UseAppHost=true','-o',output],{log:s=>process.stdout.write(s)});
    await fs.rm(path.join(runtime,'preparer'),{recursive:true,force:true});
    await fs.rename(output,path.join(runtime,'preparer'));
    const manifest=JSON.parse(await fs.readFile(path.join(runtime,'launcher-manifest.json'),'utf8'));
    Object.assign(manifest,{preparerHost:host,preparerRuntimeId:`${platform}-${process.arch}`,preparerHostSha256:await hash(path.join(runtime,'preparer',host)),
      preparerSha256:await hash(path.join(runtime,'preparer/PrepareTModLoader.dll'))});
    await fs.writeFile(path.join(runtime,'launcher-manifest.json'),JSON.stringify(manifest,null,2));
  } finally {await fs.rm(output,{recursive:true,force:true});}
}
main().catch(error=>{console.error(error.message);process.exitCode=1;});
