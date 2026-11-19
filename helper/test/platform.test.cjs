const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs/promises');
const os=require('node:os');
const path=require('node:path');
const {steamCandidates,signerName,resourcesIn}=require('../src/platform.cjs');
const {archivePayload,readIpa,extractZip,safeName}=require('../src/archive.cjs');
const {buildPersonalIpa,hash}=require('../src/pipeline.cjs');
const {pruneBuilds}=require('../src/cleanup.cjs');
async function temporary(t) {
  const root=await fs.mkdtemp(path.join(os.tmpdir(),'ather-platform-test-'));
  t.after(()=>fs.rm(root,{recursive:true,force:true}));return root;
}
test('Steam paths and signer names match each desktop OS',()=>{
  assert.equal(steamCandidates({platform:'win32',env:{'ProgramFiles(x86)':'D:\\Apps'}})[0],'D:\\Apps\\Steam');
  assert(steamCandidates({platform:'linux',home:'/home/test'}).includes('/home/test/.var/app/com.valvesoftware.Steam/.local/share/Steam'));
  assert.equal(signerName('win32'),'ather-sideload.exe');assert.equal(signerName('linux'),'ather-sideload');
});
test('ZIP paths reject traversal, Windows device names and alternate streams',()=>{
  for(const name of ['../escape','/escape','dir\\escape','dir/file:stream','CON.txt','dir/../escape','dir/trailing.'])
    assert.throws(()=>safeName(name),/Unsafe/);
});
test('portable IPA archive can be inspected/extracted without ditto or Python',async t=>{
  const root=await temporary(t),payload=path.join(root,'Payload'),app=path.join(payload,'Launcher.app');
  await fs.mkdir(app,{recursive:true});await fs.writeFile(path.join(app,'Info.plist'),require('plist').build({CFBundleIdentifier:'com.ather.test'}));
  await fs.writeFile(path.join(app,'Launcher'),'executable');
  const ipa=path.join(root,'launcher.ipa');await archivePayload(payload,ipa);
  const original=await hash(ipa);
  await assert.rejects(()=>archivePayload(payload,ipa),{code:'EEXIST'});
  assert.equal(await hash(ipa),original,'existing archives are never overwritten');
  assert.equal((await readIpa(ipa)).bundleId,'com.ather.test');
  await extractZip(ipa,path.join(root,'extracted'));
  assert.equal(await fs.readFile(path.join(root,'extracted/Payload/Launcher.app/Launcher'),'utf8'),'executable');
});
for(const platform of ['win32','linux']) for(const native of [false,true]) test(`${platform} ${native?'self-contained':'portable'} preparation plan uses no Xcode (mocked commands)`,async t=>{
  const root=await temporary(t),runtimeRoot=path.join(root,'runtime'),payload=path.join(root,'Payload'),app=path.join(payload,'Launcher.app');
  await fs.mkdir(app,{recursive:true});await fs.writeFile(path.join(app,'Info.plist'),require('plist').build({CFBundleIdentifier:'com.ather.test'}));
  await fs.mkdir(path.join(runtimeRoot,'preparer'),{recursive:true});
  await archivePayload(payload,path.join(runtimeRoot,'launcher.ipa'));
  await fs.writeFile(path.join(runtimeRoot,'preparer/PrepareTModLoader.dll'),'managed-tool');
  await fs.writeFile(path.join(runtimeRoot,'launcher-manifest.json'),JSON.stringify({schema:1,gameContentInIpa:false,bundleId:'com.ather.test',terrariaSha256:'unused-for-legacy',
    ipaSha256:await hash(path.join(runtimeRoot,'launcher.ipa')),preparerSha256:await hash(path.join(runtimeRoot,'preparer/PrepareTModLoader.dll'))}));
  const nativeHost=platform==='win32'?'PrepareTModLoader.exe':'PrepareTModLoader';
  if(native) {
    await fs.writeFile(path.join(runtimeRoot,'preparer',nativeHost),'native-host');
    const manifest=JSON.parse(await fs.readFile(path.join(runtimeRoot,'launcher-manifest.json'),'utf8'));
    Object.assign(manifest,{preparerHost:nativeHost,preparerRuntimeId:`${platform==='win32'?'win':'linux'}-x64`,preparerHostSha256:await hash(path.join(runtimeRoot,'preparer',nativeHost))});
    await fs.writeFile(path.join(runtimeRoot,'launcher-manifest.json'),JSON.stringify(manifest));
  }
  const depot=path.join(root,'Steam/steamapps/content/app_105600/depot_105603'),resources=path.join(depot,'Terraria.app/Contents/Resources');
  await fs.mkdir(path.join(resources,'Content'),{recursive:true});
  for(const name of ['Terraria.exe','FNA.dll']) await fs.writeFile(path.join(resources,name),'original');
  assert.equal(await resourcesIn(depot),resources);
  const calls=[];
  const build=await buildPersonalIpa({source:'',platform,arch:'x64',runtimeRoot,versionId:'legacy',outputRoot:path.join(root,'data/personal-builds'),
    steam:{'105600':{directory:depot,resources,buildId:'test'}},log:()=>{},
    download:async(_profile,tmp)=>({directory:tmp,tag:'v0.11.8.11',sha256:'test'}),
    execute:async(command,args)=>{
      calls.push(command);
      if((command==='dotnet' && args[0].endsWith('PrepareTModLoader.dll')) || path.basename(command)===nativeHost) {
        const prepared=args.at(-1);await fs.mkdir(prepared,{recursive:true});await fs.writeFile(path.join(prepared,'tModLoader.Legacy.exe'),'prepared');
      }
    }});
  assert.deepEqual(calls,native?[path.join(runtimeRoot,'preparer',nativeHost)]:['dotnet','dotnet']);
  assert.equal((await readIpa(build.ipa)).bundleId,'com.ather.test');
  await fs.access(path.join(build.contentRoot,'tModLoader-1.3/tModLoader.Legacy.exe'));
  assert.equal(await fs.readFile(path.join(resources,'Terraria.exe'),'utf8'),'original');
  await pruneBuilds(path.join(root,'data'));
  await assert.rejects(fs.access(build.ipa));
});
