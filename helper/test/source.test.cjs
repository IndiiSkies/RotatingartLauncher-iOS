const {test} = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const os = require('node:os');
const path = require('node:path');
const {isSource,resolveSource} = require('../src/source.cjs');
test('packaged helper resolves the surrounding checkout instead of app Resources',async t=>{
  const root=await fs.realpath(await fs.mkdtemp(path.join(os.tmpdir(),'ather-source-')));
  t.after(()=>fs.rm(root,{recursive:true,force:true}));
  for(const file of ['RotatingArtLauncher.iOS.csproj','scripts/build-ios.sh','scripts/prepare-tmodloader/Program.cs']) {
    await fs.mkdir(path.dirname(path.join(root,file)),{recursive:true});await fs.writeFile(path.join(root,file),'source');
  }
  const executable=path.join(root,'helper/dist/mac-arm64/Ather Helper.app/Contents/MacOS/Ather Helper');
  assert.equal(await resolveSource({executable}),root);
  assert.equal(await isSource(path.dirname(executable)),false);
});
test('standalone helper returns no source instead of fabricating a bundle path',async()=>{
  assert.equal(await resolveSource({executable:'/nonexistent/Ather Helper.app/Contents/MacOS/Ather Helper'}),'');
});
