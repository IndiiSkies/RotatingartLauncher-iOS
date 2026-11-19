const fs = require('node:fs/promises');
const path = require('node:path');
const {run} = require('./process.cjs');
const os = require('node:os');
const {version, downloadRelease, copyDirectoryVerified} = require('./versions.cjs');
const {copyCleanGame} = require('./clean-content.cjs');
const {isSource} = require('./source.cjs');
const {registerTemporary,cleanTemporary,removeJob} = require('./cleanup.cjs');
const {archivePayload,readIpa} = require('./archive.cjs');
const {resourcesIn} = require('./platform.cjs');
const {createHash} = require('node:crypto');
const {createReadStream} = require('node:fs');

async function hash(file) {
  const h = createHash('sha256');
  for await (const block of createReadStream(file)) h.update(block);
  return h.digest('hex');
}
async function copyTree(source, destination) {
  await fs.mkdir(destination, {recursive: true});
  for (const entry of await fs.readdir(source, {withFileTypes: true})) {
    const from = path.join(source, entry.name), to = path.join(destination, entry.name);
    if (entry.isSymbolicLink()) throw Error(`Symlink in game content: ${from}. Use an unmodified Steam installation.`);
    if (entry.isDirectory()) await copyTree(from, to);
    else if (entry.isFile()) await fs.copyFile(from, to);
    else throw Error(`Unsupported content file: ${from}`);
  }
}
async function assertGameFree(app) {
  for (const entry of await fs.readdir(app, {withFileTypes: true})) {
    const file = path.join(app, entry.name);
    if (entry.name === 'BundledGames' || /^(Terraria|tModLoader)(\.|$)/i.test(entry.name))
      throw Error(`Game content is not allowed in the IPA: ${file}`);
    if (entry.isDirectory()) await assertGameFree(file);
  }
}
async function stageContent(vanilla, prepared, contentRoot, folder = 'tModLoader') {
  // Legacy is self-contained after preparation; shipping an unrelated vanilla
  // executable alongside it could expose an unsupported standalone game entry.
  if (folder !== 'tModLoader-1.3') await copyCleanGame(vanilla, path.join(contentRoot, 'Terraria'), 'vanilla');
  if (!['tModLoader','tModLoader-1.3'].includes(folder)) throw Error('Invalid loader folder.');
  await copyCleanGame(prepared, path.join(contentRoot, folder), 'prepared');
}
async function buildPersonalIpa({source, outputRoot, steam, versionId = 'modern', log, signal, execute = run, download = downloadRelease, runtimeRoot, platform = process.platform, arch = process.arch, preferSource = true}) {
  const fromSource = preferSource && platform === 'darwin' && await isSource(source);
  if (fromSource) {
    const relativeOutput = path.relative(source, outputRoot);
    if (!relativeOutput || (!relativeOutput.startsWith('..' + path.sep) && !path.isAbsolute(relativeOutput)))
      throw Error('Build output must be outside the launcher source checkout.');
  }
  const selected = version(versionId);
  const options = {log, signal};
  let runtime;
  if (!fromSource) {
    if(!runtimeRoot) throw Error('This installation needs the bundled game-free IPA and preparation tool. Build release assets on macOS, then package the helper for this OS.');
    try {
      runtime=JSON.parse(await fs.readFile(path.join(runtimeRoot,'launcher-manifest.json'),'utf8'));
      if(runtime.schema!==1 || runtime.gameContentInIpa!==false || await hash(path.join(runtimeRoot,'launcher.ipa'))!==runtime.ipaSha256 ||
         await hash(path.join(runtimeRoot,'preparer/PrepareTModLoader.dll'))!==runtime.preparerSha256)
        throw Error('Runtime checksum mismatch');
      if((await readIpa(path.join(runtimeRoot,'launcher.ipa'))).bundleId!==runtime.bundleId) throw Error('Launcher bundle identity mismatch');
      if(runtime.preparerHost) {
        const expectedHost=platform==='win32'?'PrepareTModLoader.exe':'PrepareTModLoader';
        const expectedRid=`${{darwin:'osx',win32:'win',linux:'linux'}[platform]}-${arch}`;
        if(runtime.preparerRuntimeId!==expectedRid) throw Error(`This preparation runtime targets ${runtime.preparerRuntimeId}; install the ${expectedRid} helper release`);
        if(runtime.preparerHost!==expectedHost || await hash(path.join(runtimeRoot,'preparer',expectedHost))!==runtime.preparerHostSha256)
          throw Error('Preparation executable checksum mismatch');
      }
    } catch(error) {throw Error(`Bundled launcher assets are missing or invalid: ${error.message}. Use a complete platform release.`);}
  }
  for (const [tool,args] of fromSource
    ? [['xcodebuild',['-version']],['dotnet',['--version']],['cmake',['--version']],['ninja',['--version']]]
    : runtime.preparerHost ? [] : [['dotnet',['--list-runtimes']]]) await execute(tool,args,options);
  if (!steam['105600']) throw Error('Install Terraria in Steam and wait for its download to finish.');
  const installedVanilla = steam['105600'].resources || await resourcesIn(steam['105600'].directory);
  if(!installedVanilla) throw Error('Compatible Terraria files are missing. Use Get compatible files in Steam, wait for the macOS depot download to finish, then Check installed files.');
  await fs.access(path.join(installedVanilla, 'Terraria.exe'));
  await fs.access(path.join(installedVanilla, 'FNA.dll'));
  if (selected.id === 'modern') {
    const compatibility = fromSource ? await fs.readFile(path.join(source,'TModLoaderCompatibility.cs'),'utf8') : '';
    const expected = fromSource ? compatibility.match(/TerrariaHash\s*=\s*"([A-Fa-f0-9]{64})"/)?.[1] : runtime.terrariaSha256;
    if (!expected) throw Error('Cannot identify the selected source checkout’s supported Terraria build.');
    if ((await hash(path.join(installedVanilla,'Terraria.exe'))).toUpperCase() !== expected.toUpperCase())
      throw Error(`Modern tModLoader requires the pinned Terraria executable; installed Steam build ${steam['105600'].buildId} does not match. Choose 1.3 Legacy, or use a supported installation. Your Steam files were not changed.`);
  }
  await fs.mkdir(outputRoot, {recursive: true});
  const job = await fs.mkdtemp(path.join(outputRoot, 'personal-'));
  let temporary, completed = false;
  const work = path.join(job, 'source');
  try {
  await fs.writeFile(path.join(job,'.ather-owned-job'),'ather-helper');
  if(fromSource) {
  log('Copying launcher source into an isolated build directory…\n');
  // No source checkout mutation, credentials, cached builds, personal game
  // content or helper dependency tree are copied into the build snapshot.
  await fs.cp(source, work, {recursive: true, filter: file => {
    const relative = path.relative(source, file);
    return !relative.split(path.sep).some(p => ['.git', '.artifacts', 'bin', 'obj', 'helper', 'node_modules', 'dist'].includes(p));
  }});
  }
  signal?.throwIfAborted();
    temporary = await fs.mkdtemp(path.join(os.tmpdir(), 'ather-download-'));
    await fs.chmod(temporary,0o700);
    await registerTemporary(job,temporary);
    const vanilla = path.join(temporary, 'Terraria');
    const prepared = path.join(temporary, selected.folder + '-prepared');
    log('Copying Terraria from the Steam library into the temporary job…\n');
    await copyCleanGame(installedVanilla, vanilla, 'vanilla');
    signal?.throwIfAborted();
    const release = await download(selected, temporary, {signal,log,execute});
    log('Preparing the selected version; incompatible files fail closed.\n');
    const nativePreparer=!fromSource && runtime.preparerHost;
    const prepArgs=fromSource ? ['run','--project',path.join(work,'scripts/prepare-tmodloader'),'-c','Release','--']
      : nativePreparer ? [] : [path.join(runtimeRoot,'preparer/PrepareTModLoader.dll')];
    await execute(nativePreparer?path.join(runtimeRoot,'preparer',runtime.preparerHost):'dotnet',[...prepArgs,...(selected.id==='legacy'?['--legacy']:[]),release.directory,vanilla,prepared],
      {...options,cwd:fromSource?work:job});
    const ipa=path.join(job,'Ather-game-free-unsigned.ipa');
    let bundleId;
    if(fromSource) {
      log('Compiling the unsigned device app…\n');
      const env={...process.env};delete env.RAL_TERRARIA_EXE;
      await execute('/bin/bash',[path.join(work,'scripts/build-ios.sh'),'ios-arm64','-p:EnableCodeSigning=false','-p:BuildIpa=true'],
        {...options,cwd:work,env});
      const appParent=path.join(work,'bin/Release/net10.0-ios/ios-arm64');
      const apps=(await fs.readdir(appParent,{withFileTypes:true})).filter(e=>e.isDirectory()&&e.name.endsWith('.app'));
      if(apps.length!==1) throw Error('Expected exactly one compiled device app.');
      const payload=path.join(job,'package/Payload'),app=path.join(payload,apps[0].name);
      await fs.mkdir(payload,{recursive:true});
      await fs.cp(path.join(appParent,apps[0].name),app,{recursive:true});
      await assertGameFree(app);
      await fs.rm(path.join(app,'_CodeSignature'),{recursive:true,force:true});
      await fs.rm(path.join(app,'embedded.mobileprovision'),{force:true});
      await archivePayload(payload,ipa,{signal});
      ({bundleId}=await readIpa(ipa));
    } else {
      log('Using the bundled game-free iOS app; no Mac is required on this computer.\n');
      await fs.copyFile(path.join(runtimeRoot,'launcher.ipa'),ipa);
      ({bundleId}=await readIpa(ipa));
    }
    const contentRoot = path.join(job, 'personal-content');
    const stagedContent = path.join(temporary, 'ready-to-copy');
    await stageContent(vanilla, prepared, stagedContent, selected.folder);
    signal?.throwIfAborted();
    log('Copying clean prepared files; original folders remain unchanged…\n');
    await copyDirectoryVerified(stagedContent, contentRoot);
    const receipt = {createdAt: new Date().toISOString(), personalBuild: true, gameContentInIpa: false, bundleId, tModLoader: {tag:release.tag, sha256:release.sha256},
      steamBuilds: Object.fromEntries(Object.entries(steam).map(([id, game]) => [id, game.buildId])),
      ipaSha256: await hash(ipa), signing: 'unsigned; sign game-free IPA, install, then transfer personal content over USB'};
    await fs.writeFile(path.join(job, 'receipt.json'), JSON.stringify(receipt, null, 2));
    await fs.rm(work,{recursive:true,force:true});
    await fs.rm(path.join(job,'package'),{recursive:true,force:true});
    completed = true;
    log('Build intermediates removed. IPA and game content are ready for step 3.\n');
    return {ipa, contentRoot, bundleId, versionId};
  } finally {
    try {await cleanTemporary(job);}
    finally {if (!completed) await removeJob(outputRoot,job);}
  }
}
module.exports = {buildPersonalIpa, assertGameFree, stageContent, copyTree, hash};
