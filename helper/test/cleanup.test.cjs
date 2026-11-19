const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs/promises');
const os=require('node:os');
const path=require('node:path');
const {registerTemporary,removeJob,pruneBuilds}=require('../src/cleanup.cjs');
const {buildPersonalIpa}=require('../src/pipeline.cjs');
const {run}=require('../src/process.cjs');
async function fixture(t) {
  const root=await fs.mkdtemp(path.join(os.tmpdir(),'ather-cleanup-test-'));
  t.after(()=>fs.rm(root,{recursive:true,force:true}));return root;
}
test('cleanup removes generated jobs and owned temp files, preserving unrelated files and links',async t=>{
  const userData=await fixture(t),root=path.join(userData,'personal-builds'),job=path.join(root,'personal-generated');
  await fs.mkdir(job,{recursive:true});await fs.writeFile(path.join(job,'.ather-owned-job'),'ather-helper');
  const temporary=await fs.mkdtemp(path.join(os.tmpdir(),'ather-download-'));
  t.after(()=>fs.rm(temporary,{recursive:true,force:true}));
  await registerTemporary(job,temporary);await fs.writeFile(path.join(temporary,'download.zip'),'archive');
  const original=path.join(userData,'Steam');await fs.mkdir(original);await fs.writeFile(path.join(original,'save.wld'),'keep');
  await fs.symlink(original,path.join(root,'personal-link'),process.platform==='win32'?'junction':'dir');
  await fs.mkdir(path.join(root,'personal-unrecognized'));await fs.writeFile(path.join(root,'personal-unrecognized/user.txt'),'keep');
  await pruneBuilds(userData);
  await assert.rejects(fs.access(job));await assert.rejects(fs.access(temporary));
  assert.equal(await fs.readFile(path.join(original,'save.wld'),'utf8'),'keep');
  assert.equal(await fs.readFile(path.join(root,'personal-unrecognized/user.txt'),'utf8'),'keep');
  await assert.rejects(removeJob(root,original),/outside/);
  await pruneBuilds(userData); // idempotent
});
test('cleanup never follows a symlink used as the build root',async t=>{
  const userData=await fixture(t),original=path.join(userData,'source');
  await fs.mkdir(original);await fs.writeFile(path.join(original,'project'),'keep');
  await fs.symlink(original,path.join(userData,'personal-builds'),process.platform==='win32'?'junction':'dir');
  await assert.rejects(pruneBuilds(userData),/linked build root/);
  assert.equal(await fs.readFile(path.join(original,'project'),'utf8'),'keep');
});
async function pipelineFixture(t) {
  const root=await fixture(t),source=path.join(root,'source'),outputRoot=path.join(root,'userData/personal-builds');
  for(const file of ['RotatingArtLauncher.iOS.csproj','scripts/build-ios.sh','scripts/prepare-tmodloader/Program.cs']) {
    const full=path.join(source,file);await fs.mkdir(path.dirname(full),{recursive:true});await fs.writeFile(full,'source');
  }
  const installation=path.join(root,'Steam/Terraria');
  const resources=path.join(installation,'Terraria.app/Contents/Resources');
  await fs.mkdir(path.join(resources,'Content'),{recursive:true});
  for(const file of ['Terraria.exe','FNA.dll']) await fs.writeFile(path.join(resources,file),'original');
  let temp;
  const download=async(_version,temporary)=>{temp=temporary;return {directory:temporary,tag:'v0.11.8.11',sha256:'test'};};
  return {source,outputRoot,resources,download,getTemp:()=>temp,steam:{'105600':{directory:installation,buildId:'test'}}};
}
test('failed build removes partial source snapshot, job and download staging',{skip:process.platform!=='darwin'},async t=>{
  const f=await pipelineFixture(t);
  await assert.rejects(buildPersonalIpa({...f,versionId:'legacy',log:()=>{},execute:async(command,args)=>{
    if(command==='dotnet' && args[0]==='run') throw Error('Injected preparation failure');
  }}),/Injected/);
  assert.deepEqual(await fs.readdir(f.outputRoot),[]);
  await assert.rejects(fs.access(f.getTemp()));
  // Failure during preflight is allowed too; it must never change originals.
  assert.equal(await fs.readFile(path.join(f.resources,'Terraria.exe'),'utf8'),'original');
});
test('successful build discards intermediates; final cleanup removes IPA and content',{skip:process.platform!=='darwin'},async t=>{
  const f=await pipelineFixture(t);
  const execute=async(command,args,options)=>{
    if(command==='dotnet' && args[0]==='run') {
      const prepared=args.at(-1);await fs.mkdir(prepared,{recursive:true});await fs.writeFile(path.join(prepared,'tModLoader.Legacy.exe'),'prepared');
    } else if(command==='/bin/bash') {
      const app=path.join(options.cwd,'bin/Release/net10.0-ios/ios-arm64/Launcher.app');await fs.mkdir(app,{recursive:true});await fs.writeFile(path.join(app,'Launcher'),'app');
      await fs.writeFile(path.join(app,'Info.plist'),require('plist').build({CFBundleIdentifier:'com.ather.test'}));
    } else if(command==='/usr/libexec/PlistBuddy') options.log('com.ather.test\n');
    else if(command==='/usr/bin/ditto') await run(command,args,options);
  };
  const build=await buildPersonalIpa({...f,versionId:'legacy',log:()=>{},execute});
  const job=path.dirname(build.ipa);
  await fs.access(build.ipa);await fs.access(build.contentRoot);
  await assert.rejects(fs.access(path.join(job,'source')));await assert.rejects(fs.access(path.join(job,'package')));
  await assert.rejects(fs.access(f.getTemp()));
  await pruneBuilds(path.dirname(f.outputRoot));
  await assert.rejects(fs.access(job));
  assert.equal(await fs.readFile(path.join(f.resources,'Terraria.exe'),'utf8'),'original');
});
test('cancelled preparation cleans its job and temporary download directory',{skip:process.platform!=='darwin'},async t=>{
  const f=await pipelineFixture(t),controller=new AbortController();
  await assert.rejects(buildPersonalIpa({...f,versionId:'legacy',log:()=>{},signal:controller.signal,
    execute:async(command,args)=>{if(command==='dotnet' && args[0]==='run') {controller.abort();controller.signal.throwIfAborted();}}
  }),/abort/i);
  assert.deepEqual(await fs.readdir(f.outputRoot),[]);
  await assert.rejects(fs.access(f.getTemp()));
  assert.equal(await fs.readFile(path.join(f.resources,'Terraria.exe'),'utf8'),'original');
});
