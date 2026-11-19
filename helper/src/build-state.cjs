const fs = require('node:fs/promises');
const path = require('node:path');
const {hash} = require('./pipeline.cjs');
const {version, VERSIONS} = require('./versions.cjs');
async function validateBuild(userData, build) {
  try {
    const profile = version(build.versionId);
    const owned = await fs.realpath(path.join(userData,'personal-builds'));
    const ipa = await fs.realpath(build.ipa), contentRoot = await fs.realpath(build.contentRoot);
    if (!ipa.startsWith(owned + path.sep) || !contentRoot.startsWith(owned + path.sep) ||
        path.dirname(ipa) !== path.dirname(contentRoot) || !/^[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+$/.test(build.bundleId)) return;
    const receipt = JSON.parse(await fs.readFile(path.join(path.dirname(ipa),'receipt.json'),'utf8'));
    if (receipt.gameContentInIpa !== false || receipt.bundleId !== build.bundleId || receipt.tModLoader?.tag !== profile.tag ||
        receipt.ipaSha256 !== await hash(ipa)) return;
    if (profile.id !== 'legacy') await fs.access(path.join(contentRoot,'Terraria/Terraria.exe'));
    await fs.access(path.join(contentRoot,profile.folder,profile.id === 'legacy' ? 'tModLoader.Legacy.exe' : 'tModLoader.dll'));
    return {...build,ipa,contentRoot};
  } catch {return undefined;}
}
async function restoreBuild(userData) {
  try {
    const pointer = JSON.parse(await fs.readFile(path.join(userData,'last-build.json'),'utf8'));
    const restored = await validateBuild(userData,pointer);
    if (restored) return restored;
  } catch { /* Older helper versions did not save a pointer. */ }
  try {
    const root = path.join(userData,'personal-builds');
    const candidates = [];
    for (const entry of await fs.readdir(root,{withFileTypes:true})) {
      if (!entry.isDirectory() || !entry.name.startsWith('personal-')) continue;
      const directory = path.join(root,entry.name);
      try {
        await fs.access(path.join(directory,'FAILED.txt'));
        continue;
      } catch (error) {if (error.code !== 'ENOENT') continue;}
      try {
        const receipt = JSON.parse(await fs.readFile(path.join(directory,'receipt.json'),'utf8'));
        const profile = VERSIONS.find(v=>v.tag === receipt.tModLoader?.tag);
        if (!profile) continue;
        candidates.push({directory,receipt,profile});
      } catch { /* Ignore incomplete builds. */ }
    }
    candidates.sort((a,b)=>String(b.receipt.createdAt).localeCompare(String(a.receipt.createdAt)));
    for (const {directory,receipt,profile} of candidates.slice(0,20)) {
      const restored = await validateBuild(userData,{ipa:path.join(directory,'Ather-game-free-unsigned.ipa'),
        contentRoot:path.join(directory,'personal-content'),bundleId:receipt.bundleId,versionId:profile.id});
      if (restored) {await rememberBuild(userData,restored); return restored;}
    }
  } catch { /* No complete build available. */ }
}
async function rememberBuild(userData, build) {
  const temporary = path.join(userData,'last-build.json.partial');
  await fs.writeFile(temporary,JSON.stringify(build),{mode:0o600});
  await fs.rename(temporary,path.join(userData,'last-build.json'));
}
module.exports = {restoreBuild,rememberBuild};
