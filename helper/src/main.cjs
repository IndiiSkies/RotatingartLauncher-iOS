const {app, BrowserWindow, ipcMain, dialog, shell, clipboard} = require('electron');
const fs = require('node:fs/promises');
const path = require('node:path');
const {pathToFileURL} = require('node:url');
const {spawn} = require('node:child_process');
const readline = require('node:readline');
const {installations} = require('./steam.cjs');
const {buildPersonalIpa} = require('./pipeline.cjs');
const {VERSIONS, version} = require('./versions.cjs');
const {pruneBuilds} = require('./cleanup.cjs');
const {isSource, resolveSource} = require('./source.cjs');
const {steamRoot:findSteamRoot,signerName,platformHelp,resourcesIn}=require('./platform.cjs');
const {PurchaseSession}=require('./purchase.cjs');
const {openAbout,track,stopAnalytics}=require('./about.cjs');
const purchase=new PurchaseSession();
const existingUserData=app.getPath('userData');
app.setName('Ather2D');
app.setPath('userData',existingUserData);
let analyticsEnabled=false;
let window, busy = false, controller, bridge, pendingPrompt, build, installedTarget, activeOperation;
let quitting = false, closing = false;
if (!app.requestSingleInstanceLock()) app.exit(0);
let source = '';
let steamRoot;
let resources;
const runtimeRoot=app.isPackaged?path.join(process.resourcesPath,'runtime'):path.resolve(__dirname,'../runtime');
const page = pathToFileURL(path.join(__dirname, '../ui/index.html')).href;
const emit = (type, value) => { if (window && !window.isDestroyed()) window.webContents.send('event', {type, value}); };
const log = text => emit('log', text);
function handle(name, fn) {
  ipcMain.handle(name, async (event, ...args) => {
    if (event.sender !== window.webContents || event.senderFrame?.url !== page) throw Error('Untrusted IPC sender');
    return fn(...args);
  });
}
async function exclusive(fn) {
  if (busy) throw Error('Another operation is running.');
  busy = true; emit('busy', true);
  activeOperation = Promise.resolve().then(fn);
  try { return await activeOperation; }
  finally { activeOperation = undefined; busy = false; emit('busy', false); }
}
async function discardBuild() {
  try {await pruneBuilds(app.getPath('userData'));}
  finally {build=undefined;installedTarget=undefined;emit('buildCleared',true);emit('transferAvailable',false);}
}
function signAndInstall(transferOnly = false) {
  return new Promise((resolve, reject) => {
    const binary = app.isPackaged ? path.join(process.resourcesPath, signerName()) :
      path.resolve(__dirname, '../sideload/target/release',signerName());
    const args = transferOnly ? ['transfer', build.contentRoot, installedTarget.bundleId, installedTarget.deviceId] :
      ['install', build.ipa, build.contentRoot, build.bundleId];
    const signerTemp=path.join(path.dirname(build.ipa),'signer-temp');
    bridge = spawn(binary, args, {stdio: ['pipe', 'pipe', 'pipe'], shell: false, windowsHide:true,
      env:{...process.env,TMPDIR:signerTemp,TMP:signerTemp,TEMP:signerTemp}});
    let installed = false;
    const lines = readline.createInterface({input: bridge.stdout});
    lines.on('line', line => {
      try {
        const message = JSON.parse(line);
        if (message.type === 'prompt') {
          pendingPrompt = message.id;
          emit('prompt', message);
        } else if (message.type === 'appInstalled') {
          if (typeof message.deviceId !== 'string' || typeof message.bundleId !== 'string') return;
          installedTarget = {deviceId: message.deviceId, bundleId: message.bundleId};
          log('Game-free app installed. Transferring personal content separately…\n');
        } else if (message.type === 'installed') { installed = true; log('App installed and game transfer complete.\n'); }
        else if (message.type === 'error') log(`${message.message}\n`);
        else if (message.type === 'status') log(`${message.message}\n`);
      } catch { /* Never echo unknown signer output: it could contain secrets. */ }
    });
    // Deliberately do not forward raw library diagnostics to UI/log files.
    bridge.stderr.resume();
    bridge.once('error', () => reject(Error('Signing bridge unavailable. Run npm run bridge in helper first.')));
    bridge.once('close', code => {
      bridge = undefined; pendingPrompt = undefined; emit('promptClosed', true);
      if (code === 0 && installed) resolve();
      else reject(Error('Installation or transfer did not complete. Local build files will be cleaned up; rebuild in step 2 to retry.'));
    });
  });
}
async function chooseSource() {
  const result = await dialog.showOpenDialog(window, {properties:['openDirectory'],
    title:'Choose the launcher source folder containing RotatingArtLauncher.iOS.csproj'});
  if (result.canceled) return false;
  const selected = await fs.realpath(result.filePaths[0]);
  if (!await isSource(selected)) throw Error('Choose the launcher project root containing RotatingArtLauncher.iOS.csproj and scripts/build-ios.sh, not the helper app or helper folder.');
  source = selected;
  await fs.writeFile(path.join(app.getPath('userData'),'source-path.json'),JSON.stringify({source}),{mode:0o600});
  emit('paths',{source,steamRoot});
  return true;
}
app.whenReady().then(async () => {
  try {analyticsEnabled=JSON.parse(await fs.readFile(path.join(app.getPath('userData'),'privacy.json'),'utf8')).analytics===true;} catch {}
  steamRoot=await findSteamRoot();
  let saved;
  try {saved = JSON.parse(await fs.readFile(path.join(app.getPath('userData'),'source-path.json'),'utf8')).source;} catch {}
  source = await resolveSource({saved, executable:app.getPath('exe'), development:app.isPackaged ? undefined : path.resolve(__dirname,'../..')});
  await pruneBuilds(app.getPath('userData'));
  window = new BrowserWindow({width: 1080, height: 880, minWidth: 780, minHeight: 650,
    title:'Ather2D',icon:path.join(__dirname,'../assets/icon.png'),
    webPreferences: {preload: path.join(__dirname, 'preload.cjs'), contextIsolation: true, nodeIntegration: false, sandbox: true}});
  window.webContents.setWindowOpenHandler(() => ({action: 'deny'}));
  window.webContents.on('will-navigate', event => event.preventDefault());
  window.loadURL(page);
  track(window,'app_open',analyticsEnabled);
  handle('about',anchor=>openAbout(window,anchor));
  handle('purchase-verify',key=>exclusive(()=>purchase.verify(key)));
  handle('privacy',async enabled=>{
    if(typeof enabled!=='boolean')throw Error('Invalid privacy preference');
    analyticsEnabled=enabled;
    await fs.writeFile(path.join(app.getPath('userData'),'privacy.json'),JSON.stringify({analytics:enabled}),{mode:0o600});
    if(enabled)track(window,'app_open',true);else stopAnalytics();
  });
  handle('state', () => ({source, steamRoot, platform: process.platform, platformHelp:platformHelp(), versions: VERSIONS,
    buildReady: !!build, versionId: build?.versionId,purchase:purchase.state(),analyticsEnabled}));
  handle('choose', async kind => {
    if (busy || !['source', 'steam'].includes(kind)) throw Error('Cannot choose that folder now.');
    let changed = false;
    if (kind === 'source') changed = await chooseSource();
    else {
      const result = await dialog.showOpenDialog(window, {properties:['openDirectory'],title:'Choose Steam folder (containing steamapps)'});
      if (!result.canceled) {steamRoot = await fs.realpath(result.filePaths[0]); changed = true;}
    }
    if (changed) {
      await discardBuild();
    }
    return {source, steamRoot, changed};
  });
  handle('steam-open', async () => {
    await shell.openExternal('steam://open/main');
  });
  handle('steam-depot',async acknowledged=>{
    if(busy) throw Error('Another operation is running.');
    if(acknowledged!==true) throw Error('Sign into the official Steam client first.');
    clipboard.writeText('download_depot 105600 105603');
    await shell.openExternal('steam://open/console');
    return 'Copied: download_depot 105600 105603. Paste it into Steam’s console and press Enter. Steam checks your signed-in account and ownership. Wait for Depot download complete, then Check installed files. Original installations are unchanged.';
  });
  handle('resources',async()=>{
    if(busy) throw Error('Another operation is running.');
    const result=await dialog.showOpenDialog(window,{properties:['openDirectory'],title:'Choose the downloaded macOS Terraria depot or Contents/Resources folder'});
    if(result.canceled) return;
    const selected=await resourcesIn(result.filePaths[0]);
    if(!selected) throw Error('Choose the macOS Steam resources containing Terraria.exe, FNA.dll and Content. Windows XNA game files are not compatible with this runtime.');
    await discardBuild();resources=selected;
    return resources;
  });
  handle('steam-install', async acknowledged => {
    if (busy) throw Error('Another operation is running.');
    if (acknowledged !== true) throw Error('Sign into the official Steam client first.');
    // This requests installation, not an unauthenticated network download.
    // The official client decides whether login and entitlement permit it.
    await shell.openExternal('steam://install/105600');
    return 'Complete Terraria installation in Steam. The selected tModLoader release will download from GitHub into temporary storage during preparation.';
  });
  handle('steam-check', async () => {
    const games=await installations(steamRoot);
    if(resources) games['105600']={directory:resources,resources,buildId:'Selected Steam resources'};
    return games;
  });
  handle('build', (versionId,compileSource=false) => exclusive(async () => {
    purchase.require();
    version(versionId);
    if(typeof compileSource!=='boolean' || (compileSource && process.platform!=='darwin')) throw Error('Source compilation requires macOS/Xcode. Use the included game-free app on Windows/Linux.');
    if(compileSource && !await isSource(source) && !await chooseSource()) throw Error('Build cancelled. Choose the iOS source folder.');
    await discardBuild();
    controller = new AbortController();
    try {
      const games = await installations(steamRoot);
      if(resources) games['105600']={directory:resources,resources,buildId:'Selected Steam resources'};
      build = await buildPersonalIpa({source, outputRoot: path.join(app.getPath('userData'), 'personal-builds'),
        steam: games, versionId, runtimeRoot, preferSource:compileSource, log, signal: controller.signal});
      track(window,'prepare_complete',analyticsEnabled);
      return build.ipa;
    } catch(error) {await discardBuild();throw error;}
    finally { controller = undefined; }
  }));
  handle('install', acknowledged => exclusive(async () => {
    purchase.require();
    if (acknowledged !== true) throw Error('Acknowledge the anisette authentication provider before signing.');
    if (!build) throw Error('Build the game-free IPA first.');
    installedTarget = undefined; emit('transferAvailable', false);
    try {
      await fs.mkdir(path.join(path.dirname(build.ipa),'signer-temp'),{recursive:true,mode:0o700});
      await fs.access(build.ipa);
      await signAndInstall();
      track(window,'install_complete',analyticsEnabled);
    } finally {await discardBuild();}
  }));
  handle('discard', () => exclusive(discardBuild));
  handle('answer', (id, value) => {
    if (!bridge || id !== pendingPrompt || typeof value !== 'string' || value.length > 4096) throw Error('Invalid signing response');
    bridge.stdin.write(JSON.stringify({id, value}) + '\n');
    pendingPrompt = undefined;
  });
  handle('cancel', () => {controller?.abort(); bridge?.kill();});
  handle('reveal', () => {if (build) shell.showItemInFolder(build.ipa);});
  handle('link', async name => {
    const links = {steam: 'https://store.steampowered.com/about/', iloader: 'https://github.com/nab138/iloader',
      anisette: 'https://github.com/nab138/isideload'};
    if (!Object.hasOwn(links, name)) throw Error('Unknown link');
    await shell.openExternal(links[name]);
  });
});
app.on('before-quit', event => {
  if (quitting) return;
  event.preventDefault();
  if (closing) return;
  closing=true;
  controller?.abort(); bridge?.kill();
  (async()=>{
    try {await activeOperation;} catch {}
    try {await discardBuild();} catch(error) {console.error('Build cleanup failed:',error.message);}
    quitting=true;app.quit();
  })();
});
app.on('window-all-closed', () => app.quit());
