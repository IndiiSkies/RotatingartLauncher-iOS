const {test} = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const path = require('node:path');
const os = require('node:os');
const {restoreBuild,rememberBuild} = require('../src/build-state.cjs');
const {hash} = require('../src/pipeline.cjs');
async function fixture(t) {
  const root=await fs.realpath(await fs.mkdtemp(path.join(os.tmpdir(),'ather-restore-')));
  t.after(()=>fs.rm(root,{recursive:true,force:true}));
  const job=path.join(root,'personal-builds/personal-test');
  const build={ipa:path.join(job,'Ather-game-free-unsigned.ipa'),contentRoot:path.join(job,'personal-content'),bundleId:'com.ather.test',versionId:'modern'};
  for(const file of ['Terraria/Terraria.exe','tModLoader/tModLoader.dll']) {
    const full=path.join(build.contentRoot,file);await fs.mkdir(path.dirname(full),{recursive:true});await fs.writeFile(full,'game');
  }
  await fs.writeFile(build.ipa,'app');
  await fs.writeFile(path.join(job,'receipt.json'),JSON.stringify({createdAt:new Date().toISOString(),gameContentInIpa:false,
    bundleId:build.bundleId,tModLoader:{tag:'v2026.03.3.0'},ipaSha256:await hash(build.ipa)}));
  return {root,build};
}
test('restores a complete verified build after app restart',async t=>{
  const {root,build}=await fixture(t);await rememberBuild(root,build);
  assert.deepEqual(await restoreBuild(root),build);
});
test('discovers builds created before state persistence existed',async t=>{
  const {root,build}=await fixture(t);
  assert.deepEqual(await restoreBuild(root),build);
});
test('does not enable sideloading with a changed IPA or missing content',async t=>{
  const {root,build}=await fixture(t);await rememberBuild(root,build);
  await fs.writeFile(build.ipa,'changed');assert.equal(await restoreBuild(root),undefined);
});
