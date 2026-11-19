const {test} = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const path = require('node:path');
const os = require('node:os');
const {version, downloadRelease, moveDirectory, ZIP_CHECK} = require('../src/versions.cjs');
const {run} = require('../src/process.cjs');
async function temporary(t) {
  const root = await fs.mkdtemp(path.join(os.tmpdir(),'ather-version-test-'));
  t.after(()=>fs.rm(root,{recursive:true,force:true})); return root;
}
test('only compatible releases can be selected, with distinct legacy destination',()=>{
  assert.equal(version('legacy').folder,'tModLoader-1.3');
  assert.equal(version('modern').tag,'v2026.03.3.0');
  assert.throws(()=>version('../../anything'),/supported/);
});
test('cross-volume move verifies the copy before removing temporary source',async t=>{
  const root=await temporary(t), source=path.join(root,'source'), destination=path.join(root,'output/ready');
  await fs.mkdir(path.join(source,'nested'),{recursive:true});
  await fs.writeFile(path.join(source,'nested/asset'),'private-game-data');
  await moveDirectory(source,destination,{rename:async()=>{throw Object.assign(Error('cross-volume'),{code:'EXDEV'});}});
  assert.equal(await fs.readFile(path.join(destination,'nested/asset'),'utf8'),'private-game-data');
  await assert.rejects(fs.access(source));
});
test('move never replaces an existing destination',async t=>{
  const root=await temporary(t), source=path.join(root,'source'), destination=path.join(root,'ready');
  await fs.mkdir(source);await fs.mkdir(destination);await fs.writeFile(path.join(destination,'save'),'keep');
  await assert.rejects(moveDirectory(source,destination),/already exists/);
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
test('archive traversal is rejected before extraction',{skip:process.platform!=='darwin'},async t=>{
  const root=await temporary(t), archive=path.join(root,'unsafe.zip');
  await run('/usr/bin/python3',['-c',"import zipfile,sys; z=zipfile.ZipFile(sys.argv[1],'w'); z.writestr('../escape','bad'); z.close()",archive]);
  await assert.rejects(run('/usr/bin/python3',['-c',ZIP_CHECK,archive]),/exited/);
});
