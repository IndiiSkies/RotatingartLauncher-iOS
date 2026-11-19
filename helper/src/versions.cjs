const fs = require('node:fs/promises');
const path = require('node:path');
const {createHash, randomUUID} = require('node:crypto');
const {Readable, Transform} = require('node:stream');
const {pipeline} = require('node:stream/promises');
const {createWriteStream} = require('node:fs');
const {run} = require('./process.cjs');
const VERSIONS = Object.freeze([
  {id: 'modern', label: 'tModLoader 2026.03.3.0', tag: 'v2026.03.3.0', asset: 'tModLoader.zip', folder: 'tModLoader', entry: 'tModLoader.dll'},
  {id: 'legacy', label: 'tModLoader 1.3 Legacy · v0.11.8.11', tag: 'v0.11.8.11', asset: 'tModLoader.Mac.v0.11.8.11.zip', folder: 'tModLoader-1.3', entry: 'tModLoader.exe'}
]);
function version(id) {
  const selected = VERSIONS.find(v => v.id === id);
  if (!selected) throw Error('Choose a supported tModLoader version.');
  return selected;
}
async function downloadRelease(selected, temporary, {signal, log = () => {}, fetcher = fetch, execute = run} = {}) {
  // All URLs come from this fixed repository and allowlisted release/asset pairs.
  selected = version(selected.id);
  const response = await fetcher(`https://api.github.com/repos/tModLoader/tModLoader/releases/tags/${selected.tag}`,
    {signal, headers: {'Accept': 'application/vnd.github+json', 'User-Agent': 'Ather-Helper'}});
  if (!response.ok) throw Error(`Cannot get selected release (${response.status}).`);
  const release = await response.json();
  const asset = release.assets?.find(a => a.name === selected.asset);
  if (release.tag_name !== selected.tag || !asset || !Number.isSafeInteger(asset.size) || asset.size <= 0 || asset.size > 512 * 1024 * 1024)
    throw Error('Selected release has no valid supported download.');
  const expectedUrl = `https://github.com/tModLoader/tModLoader/releases/download/${selected.tag}/${selected.asset}`;
  if (asset.browser_download_url !== expectedUrl) throw Error('Unexpected release asset URL.');
  const archive = path.join(temporary, 'release.zip');
  const partial = `${archive}.partial`;
  const download = await fetcher(expectedUrl, {signal});
  if (!download.ok || !download.body) throw Error(`Release download failed (${download.status}).`);
  let bytes = 0;
  const sha = createHash('sha256');
  const meter = new Transform({transform(chunk, _encoding, callback) {
    bytes += chunk.length;
    if (bytes > asset.size) return callback(Error('Release download exceeded expected size.'));
    sha.update(chunk); callback(null, chunk);
  }});
  log(`Downloading ${selected.label} into system temporary storage…\n`);
  try {
    await pipeline(Readable.fromWeb(download.body), meter, createWriteStream(partial, {flags:'wx', mode:0o600}), {signal});
    const digest = sha.digest('hex');
    if (bytes !== asset.size) throw Error('Incomplete release download.');
    if (asset.digest && (!/^sha256:[a-f0-9]{64}$/i.test(asset.digest) || asset.digest.toLowerCase() !== `sha256:${digest}`))
      throw Error('Release checksum does not match GitHub metadata.');
    await fs.rename(partial, archive);
    const extracted = path.join(temporary, 'release');
    await fs.mkdir(extracted);
    // Validate entries before extraction: disallow traversal, symlinks, duplicate
    // case-folded paths and excessive expanded size. Python is part of Xcode's
    // developer tools; a missing interpreter fails before extraction.
    await execute('/usr/bin/python3', ['-c', ZIP_CHECK, archive], {signal, log});
    await execute('/usr/bin/ditto', ['-x','-k',archive,extracted], {signal, log});
    const roots = await findRoots(extracted, selected.entry);
    if (roots.length !== 1) throw Error('Selected release has an unexpected layout.');
    return {directory:roots[0], tag:selected.tag, sha256:digest};
  } finally {await fs.rm(partial, {force:true});}
}
const ZIP_CHECK = `import sys,zipfile,pathlib,stat
seen=set(); total=0
with zipfile.ZipFile(sys.argv[1]) as z:
 for e in z.infolist():
  p=pathlib.PurePosixPath(e.filename)
  if p.is_absolute() or '..' in p.parts or '\\\\' in e.filename or ':' in e.filename or stat.S_ISLNK(e.external_attr >> 16): raise ValueError('Unsafe archive entry')
  key=str(p).casefold()
  if key in seen: raise ValueError('Duplicate archive path')
  seen.add(key); total+=e.file_size
  if total>2147483648 or len(seen)>100000: raise ValueError('Archive too large')
`;
async function findRoots(root, entry) {
  const result = [];
  for (const item of await fs.readdir(root, {withFileTypes:true})) {
    if (item.isSymbolicLink()) throw Error('Symlink in release archive.');
    const file = path.join(root,item.name);
    if (item.isDirectory()) result.push(...await findRoots(file,entry));
    else if (item.name === entry) result.push(root);
  }
  return result;
}
async function treeDigest(root) {
  const sha = createHash('sha256');
  const entries = await fs.readdir(root,{withFileTypes:true});
  for (const entry of entries.sort((a,b)=>a.name.localeCompare(b.name))) {
    if (entry.isSymbolicLink()) throw Error('Cannot move a tree containing symlinks.');
    sha.update(JSON.stringify([entry.name,entry.isDirectory()]));
    if (entry.isDirectory()) sha.update(await treeDigest(path.join(root,entry.name)));
    else {
      const {createReadStream} = require('node:fs');
      for await (const chunk of createReadStream(path.join(root,entry.name))) sha.update(chunk);
    }
  }
  return sha.digest('hex');
}
async function moveDirectory(source, destination, {rename = fs.rename} = {}) {
  try {await fs.lstat(destination); throw Error('Move destination already exists.');}
  catch(e) {if(e.code !== 'ENOENT') throw e;}
  await fs.mkdir(path.dirname(destination), {recursive:true});
  try {await rename(source,destination); return;}
  catch(e) {if(e.code !== 'EXDEV') throw e;}
  const staging = `${destination}.partial-${randomUUID()}`;
  try {
    const expected = await treeDigest(source);
    await fs.cp(source,staging,{recursive:true,errorOnExist:true,force:false});
    if (await treeDigest(staging) !== expected) throw Error('Move verification failed. Source retained.');
    await fs.rename(staging,destination);
    // Source is an owned temporary staging directory, never a Steam installation.
    await fs.rm(source,{recursive:true});
  } finally {await fs.rm(staging,{recursive:true,force:true});}
}
module.exports = {VERSIONS, version, downloadRelease, moveDirectory, ZIP_CHECK};
