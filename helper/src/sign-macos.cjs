// Sign an existing game-free desktop build; no credentials are embedded in source.
const fs=require('node:fs/promises');
const path=require('node:path');
const os=require('node:os');
const {execFileSync}=require('node:child_process');
const {signAsync}=require('@electron/osx-sign');
const {run}=require('./process.cjs');
const {hash}=require('./pipeline.cjs');
async function nativeFiles(directory){
  const files=[];
  for(const entry of await fs.readdir(directory,{withFileTypes:true})){
    const file=path.join(directory,entry.name);
    if(entry.isSymbolicLink())continue;
    if(entry.isDirectory())files.push(...await nativeFiles(file));
    else if(entry.isFile()){
      const handle=await fs.open(file,'r');const header=Buffer.alloc(4);
      try {const {bytesRead}=await handle.read(header,0,4,0);if(bytesRead===4 && [0xfeedface,0xfeedfacf,0xcafebabe,0xcafebabf,0xcefaedfe,0xcffaedfe].includes(header.readUInt32BE(0)))files.push(file);}
      finally{await handle.close();}
    }
  }
  return files;
}
async function main(){
  if(process.platform!=='darwin')throw Error('macOS signing requires a Mac.');
  const helper=path.resolve(__dirname,'..'),original=path.join(helper,'dist/mac-arm64/Ather2D.app');
  const identities=execFileSync('security',['find-identity','-v','-p','codesigning'],{encoding:'utf8'});
  const candidates=[...identities.matchAll(/([A-F0-9]{40}) "(Developer ID Application:[^"]+)"/g)];
  const chosen=process.env.ATHER_SIGN_IDENTITY?candidates.find(m=>m[1]===process.env.ATHER_SIGN_IDENTITY||m[2]===process.env.ATHER_SIGN_IDENTITY):candidates.length===1?candidates[0]:undefined;
  if(!chosen)throw Error('Install one valid Developer ID Application identity, or select it with ATHER_SIGN_IDENTITY.');
  const temporary=await fs.mkdtemp(path.join(os.tmpdir(),'ather-mac-sign-'));
  try{
    const app=path.join(temporary,'Ather2D.app');
    await run('ditto',[original,app]);
    // Finder/File Provider metadata is not valid in a code-signed app bundle.
    // Clean only this isolated signing copy, never the user's original files.
    await run('xattr',['-cr',app]);
    const resources=path.join(app,'Contents/Resources');
    const entitlements=path.join(helper,'build/entitlements.mac.plist');
    const files=await nativeFiles(resources);
    console.log(`Signing ${files.length} native resource binaries…`);
    for(const file of files){
      const args=['--force','--sign',chosen[1],'--timestamp','--options','runtime'];
      if(path.basename(file)==='PrepareTModLoader')args.push('--entitlements',entitlements,'--identifier','com.ather.helper.preparer');
      else if(path.basename(file)==='ather-sideload')args.push('--identifier','com.ather.helper.sideload');
      await run('codesign',[...args,file]);
    }
    // Signing changes apphost bytes. Update its integrity manifest BEFORE sealing
    // the outer app, and prevent the Electron signer from signing it a second time.
    const manifestFile=path.join(resources,'runtime/launcher-manifest.json');
    const manifest=JSON.parse(await fs.readFile(manifestFile,'utf8'));
    manifest.preparerHostSha256=await hash(path.join(resources,'runtime/preparer',manifest.preparerHost));
    await fs.writeFile(manifestFile,JSON.stringify(manifest,null,2));
    const native=new Set(await nativeFiles(path.join(app,'Contents')));
    await signAsync({app,identity:chosen[1],platform:'darwin',type:'distribution',version:'45.4.1',
      preAutoEntitlements:false,preEmbedProvisioningProfile:false,
      ignore:file=>file.startsWith(resources+path.sep) ||
        (!file.endsWith('.app') && !file.endsWith('.framework') && !native.has(file)),
      optionsForFile:()=>({entitlements,hardenedRuntime:true}),gatekeeperAssess:false});
    await run('codesign',['--verify','--deep','--strict','--verbose=2',app],{log:s=>process.stdout.write(s)});
    // Exercise the signed CoreCLR host without game files or account access.
    const prep=path.join(resources,'runtime/preparer',manifest.preparerHost);
    const result=require('node:child_process').spawnSync(prep,[],{encoding:'utf8'});
    if(result.error || result.signal || !/usage/i.test((result.stdout||'')+(result.stderr||'')))throw Error('Signed preparation tool did not start normally.');
    const output=path.join(helper,'dist/mac-signed');
    await fs.mkdir(output,{recursive:true});
    const destination=path.join(output,'Ather2D.app');
    await fs.rm(destination,{recursive:true,force:true});
    await run('ditto',[app,destination]);
    // Copying into a File Provider/Finder-managed directory can reintroduce
    // disallowed metadata. This is before notarization/ticket stapling.
    await run('xattr',['-cr',destination]);
    await run('codesign',['--verify','--deep','--strict',destination]);
    console.log('Signed and verified application ready in helper/dist/mac-signed/Ather2D.app');
  }finally{await fs.rm(temporary,{recursive:true,force:true});}
}
main().catch(e=>{console.error(e.message);process.exitCode=1;});
