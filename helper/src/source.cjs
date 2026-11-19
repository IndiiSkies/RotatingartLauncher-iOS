const fs = require('node:fs/promises');
const path = require('node:path');
async function isSource(directory) {
  if (!directory) return false;
  try {
    for (const file of ['RotatingArtLauncher.iOS.csproj','scripts/build-ios.sh','scripts/prepare-tmodloader/Program.cs'])
      if (!(await fs.stat(path.join(directory,file))).isFile()) return false;
    return true;
  } catch {return false;}
}
async function resolveSource({saved, executable, development}) {
  const candidates = [saved, development];
  let parent = path.dirname(executable);
  while (true) {
    candidates.push(parent);
    const next = path.dirname(parent);
    if (next === parent) break;
    parent = next;
  }
  for (const candidate of candidates) if (await isSource(candidate)) return fs.realpath(candidate);
  return '';
}
module.exports = {isSource,resolveSource};
