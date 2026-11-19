const fs=require('node:fs/promises');
const path=require('node:path');
const os=require('node:os');
function steamCandidates({platform=process.platform,home=os.homedir(),env=process.env}={}) {
  if(platform==='win32') {
    const p=path.win32;
    return [p.join(env['ProgramFiles(x86)']||'C:\\Program Files (x86)','Steam'),p.join(env.ProgramFiles||'C:\\Program Files','Steam')];
  }
  if(platform==='linux') return ['.local/share/Steam','.steam/steam','.steam/root','.var/app/com.valvesoftware.Steam/.local/share/Steam'].map(p=>path.posix.join(home,p));
  return [path.join(home,'Library/Application Support/Steam')];
}
async function steamRoot(options) {
  const candidates=steamCandidates(options);
  for(const candidate of candidates) {try {await fs.access(path.join(candidate,'steamapps'));return candidate;} catch {}}
  return candidates[0];
}
async function resourcesIn(directory) {
  for(const candidate of [path.join(directory,'Terraria.app/Contents/Resources'),directory]) {
    try {
      for(const file of ['Terraria.exe','FNA.dll','Content']) await fs.access(path.join(candidate,file));
      return candidate;
    } catch {}
  }
}
function signerName(platform=process.platform) {return platform==='win32'?'ather-sideload.exe':'ather-sideload';}
function platformHelp(platform=process.platform) {
  if(platform==='win32') return 'Windows: install Apple device drivers (iTunes/Apple Mobile Device Support). Connect your iPhone over USB and trust this computer. Complete releases include the preparation runtime.';
  if(platform==='linux') return 'Linux: install usbmuxd and your distribution’s iPhone USB/udev support. Start usbmuxd and trust this computer on your iPhone. Complete releases include the preparation runtime.';
  return 'macOS: the bundled app needs no Xcode or .NET installation. Optional source builds require Xcode, .NET 10 SDK, CMake and Ninja. USB support is included in macOS.';
}
module.exports={steamCandidates,steamRoot,resourcesIn,signerName,platformHelp};
