const fs = require('node:fs/promises');
const path = require('node:path');
const PERSONAL = new Set(['player','players','world','worlds','mods','modconfigs','resourcepacks','resource packs',
  'saves','save','logs','crashlogs','screenshots','backups','favorites']);
const VANILLA_FILES = new Set(['terraria.exe','terraria.exe.config','fna.dll','relogic.dll','newtonsoft.json.dll',
  'ionic.zip.cf.dll','ionic.zip.dll','monogame.framework.dll']);
function personal(name) {
  return PERSONAL.has(name.toLowerCase()) || /\.(?:plr|tplr|wld|twld|tmod|map|bak)(?:\.|$)/i.test(name);
}
async function copyCleanGame(source, destination, kind = 'vanilla') {
  if (!['vanilla','prepared'].includes(kind)) throw Error('Invalid game copy policy');
  if ((await fs.lstat(source)).isSymbolicLink()) throw Error('Symlink game root is not supported');
  async function walk(from, to, depth) {
    await fs.mkdir(to,{recursive:true});
    for (const entry of await fs.readdir(from,{withFileTypes:true})) {
      if (personal(entry.name)) continue;
      const lower = entry.name.toLowerCase();
      if (entry.isSymbolicLink() && (depth > 0 || lower === 'content' || lower === 'libraries' || VANILLA_FILES.has(lower)))
        throw Error(`Symlink in required game content: ${path.join(from,entry.name)}`);
      if (depth === 0) {
        const permitted = entry.isDirectory()
          ? lower === 'content' || (kind === 'prepared' && lower === 'libraries')
          : kind === 'vanilla' ? VANILLA_FILES.has(lower)
          : lower === '.ral-tmodloader' || /\.(?:dll|exe|config|deps\.json|runtimeconfig\.json)$/i.test(lower);
        if (!permitted) continue;
      }
      const input=path.join(from,entry.name), output=path.join(to,entry.name);
      if (entry.isSymbolicLink()) throw Error(`Symlink in required game content: ${input}`);
      if (entry.isDirectory()) await walk(input,output,depth+1);
      else if (entry.isFile()) await fs.copyFile(input,output,require('node:fs').constants.COPYFILE_EXCL);
      else throw Error(`Unsupported game file: ${input}`);
    }
  }
  await walk(source,destination,0);
}
module.exports = {copyCleanGame, personal};
