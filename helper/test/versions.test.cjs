const {test} = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const path = require('node:path');
const os = require('node:os');
const {version, downloadRelease, copyDirectoryVerified} = require('../src/versions.cjs');
const {extractZip} = require('../src/archive.cjs');
async function temporary(t) {
  const root = await fs.mkdtemp(path.join(os.tmpdir(),'ather-version-test-'));
  t.after(()=>fs.rm(root,{recursive:true,force:true})); return root;
}
test('only compatible releases can be selected, with distinct legacy destination',()=>{
  assert.equal(version('legacy').folder,'tModLoader-1.3');
  assert.equal(version('modern').tag,'v2026.03.3.0');
  assert.throws(()=>version('../../anything'),/supported/);
});
test('verified copy keeps the original directory and all its files',async t=>{
  const root=await temporary(t), source=path.join(root,'source'), destination=path.join(root,'output/ready');
  await fs.mkdir(path.join(source,'nested'),{recursive:true});
  await fs.writeFile(path.join(source,'nested/asset'),'private-game-data');
  await copyDirectoryVerified(source,destination);
  assert.equal(await fs.readFile(path.join(destination,'nested/asset'),'utf8'),'private-game-data');
  assert.equal(await fs.readFile(path.join(source,'nested/asset'),'utf8'),'private-game-data');
});
test('copy never replaces an existing destination',async t=>{
  const root=await temporary(t), source=path.join(root,'source'), destination=path.join(root,'ready');
  await fs.mkdir(source);await fs.mkdir(destination);await fs.writeFile(path.join(destination,'save'),'keep');
  await assert.rejects(copyDirectoryVerified(source,destination),/already exists/);
  assert.equal(await fs.readFile(path.join(destination,'save'),'utf8'),'keep');
  await fs.access(source);
});
test('incomplete release download never reaches archive extraction',async t=>{
  const root=await temporary(t), selected=version('modern');let extracted=false,calls=0;
  const fetcher=async()=>++calls===1?new Response(JSON.stringify({tag_name:selected.tag,assets:[{
    name:selected.asset,size:100,browser_download_url:`https://github.com/tModLoader/tModLoader/releases/download/${selected.tag}/${selected.asset}`
  }]})):new Response('short');
  await assert.rejects(downloadRelease(selected,root,{fetcher,execute:async()=>{extracted=true;}}),/Incomplete/);
  assert.equal(extracted,false);await assert.rejects(fs.access(path.join(root,'release.zip.partial')));
});
test('archive traversal is rejected before extraction',async t=>{
  const root=await temporary(t),archive=path.join(root,'unsafe.zip');
  const zip=new (require('yazl').ZipFile)();
  const chunks=[];zip.outputStream.on('data',b=>chunks.push(b));
  const ended=new Promise(resolve=>zip.outputStream.on('end',resolve));
  zip.addBuffer(Buffer.from('bad'),'valid.txt');zip.end();await ended;
  // Keep ZIP header lengths valid while replacing both entry names.
  const bytes=Buffer.concat(chunks);
  for(let at=bytes.indexOf('valid.txt');at>=0;at=bytes.indexOf('valid.txt',at+9)) bytes.write('../bad.tx',at);
  await fs.writeFile(archive,bytes);
  const output=path.join(root,'extracted');
  await assert.rejects(extractZip(archive,output),/invalid|Unsafe/i);
  await assert.rejects(fs.access(output));
});
