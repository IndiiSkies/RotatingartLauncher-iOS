const fs = require('node:fs/promises');
const path = require('node:path');
const {resourcesIn}=require('./platform.cjs');

// Steam remains the downloader and authentication authority. Never parse saved
// credentials or treat a loginusers.vdf entry as proof of a live login.
function parseVdf(text) {
  const tokens = [...text.matchAll(/"((?:\\.|[^"\\])*)"|([{}])/g)].map(m =>
    m[2] || m[1].replace(/\\(["\\])/g, '$1'));
  let index = 0;
  function object(nested = false) {
    const result = Object.create(null);
    while (index < tokens.length) {
      const key = tokens[index++];
      if (key === '}') { if (!nested) throw Error('Invalid Steam manifest'); return result; }
      if (key === '{' || index >= tokens.length) throw Error('Invalid Steam manifest');
      const value = tokens[index++];
      if (value === '}') throw Error('Invalid Steam manifest');
      result[key] = value === '{' ? object(true) : value;
    }
    if (nested) throw Error('Incomplete Steam manifest');
    return result;
  }
  return object();
}
async function installations(steamRoot) {
  const roots = new Set([steamRoot]);
  try {
    const config = parseVdf(await fs.readFile(path.join(steamRoot, 'steamapps/libraryfolders.vdf'), 'utf8'));
    for (const item of Object.values(config.libraryfolders || {}))
      if (item && typeof item === 'object' && typeof item.path === 'string') roots.add(item.path);
  } catch (e) { if (e.code !== 'ENOENT') throw e; }
  const found = {};
  for (const root of roots) for (const id of ['105600', '1281930']) {
    try {
      const state = parseVdf(await fs.readFile(path.join(root, `steamapps/appmanifest_${id}.acf`), 'utf8')).AppState;
      if (!state || state.appid !== id || state.StateFlags !== '4' || !state.installdir) continue;
      const directory = path.resolve(root, 'steamapps/common', state.installdir);
      const common = path.resolve(root, 'steamapps/common');
      if (!directory.startsWith(common + path.sep)) throw Error('Unsafe install path in Steam manifest');
      if (!(await fs.stat(directory)).isDirectory()) continue;
      found[id] = {directory, buildId: state.buildid || 'unknown'};
    } catch (e) { if (e.code !== 'ENOENT') throw e; }
  }
  // The compatibility runtime consumes the macOS depot on every host OS.
  // Steam's console downloads it locally after authenticating the user.
  if(found['105600']) found['105600'].resources=await resourcesIn(found['105600'].directory);
  for(const root of roots) {
    if(found['105600']?.resources) break;
    const depot=await resourcesIn(path.join(root,'steamapps/content/app_105600/depot_105603'));
    if(depot) {found['105600']={directory:path.join(root,'steamapps/content/app_105600/depot_105603'),resources:depot,buildId:'Steam macOS depot 105603'};break;}
  }
  return found;
}
module.exports = {parseVdf, installations};
