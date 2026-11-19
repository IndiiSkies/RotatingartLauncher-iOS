const {test} = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const os = require('node:os');
const path = require('node:path');
const {parseVdf, installations} = require('../src/steam.cjs');
const {assertGameFree, stageContent} = require('../src/pipeline.cjs');
const {run} = require('../src/process.cjs');
const {copyCleanGame} = require('../src/clean-content.cjs');

test('reads multiple Steam libraries but accepts only completely installed apps', async t => {
  const root = await fs.mkdtemp(path.join(os.tmpdir(), 'ather-test-'));
  t.after(() => fs.rm(root, {recursive:true, force:true}));
  const secondary = path.join(root, 'other library');
  await fs.mkdir(path.join(root, 'steamapps'), {recursive:true});
  await fs.mkdir(path.join(secondary, 'steamapps/common/Terraria'), {recursive:true});
  await fs.writeFile(path.join(root, 'steamapps/libraryfolders.vdf'), `"libraryfolders" { "0" { "path" "${secondary}" } }`);
  await fs.writeFile(path.join(secondary, 'steamapps/appmanifest_105600.acf'), '"AppState" { "appid" "105600" "StateFlags" "4" "installdir" "Terraria" "buildid" "123" }');
  await fs.writeFile(path.join(root, 'steamapps/appmanifest_1281930.acf'), '"AppState" { "appid" "1281930" "StateFlags" "6" "installdir" "tModLoader" }');
  const result = await installations(root);
  assert.equal(result['105600'].buildId, '123');
  assert.equal(result['105600'].directory, path.join(secondary, 'steamapps/common/Terraria'));
  assert.equal(result['1281930'], undefined);
});
test('rejects Steam manifest traversal and malformed VDF', async t => {
  assert.throws(() => parseVdf('"a" { "b" "c"'), /Incomplete/);
  const root = await fs.mkdtemp(path.join(os.tmpdir(), 'ather-test-'));
  t.after(() => fs.rm(root, {recursive:true, force:true}));
  await fs.mkdir(path.join(root, 'steamapps'), {recursive:true});
  await fs.writeFile(path.join(root, 'steamapps/appmanifest_105600.acf'), '"AppState" { "appid" "105600" "StateFlags" "4" "installdir" "../../outside" }');
  await assert.rejects(installations(root), /Unsafe/);
});
test('stages games separately without placing them in the app', async t => {
  const root = await fs.mkdtemp(path.join(os.tmpdir(), 'ather-test-'));
  t.after(() => fs.rm(root, {recursive:true, force:true}));
  const app = path.join(root, 'Payload/Launcher.app');
  const vanilla = path.join(root, 'vanilla'), prepared = path.join(root, 'prepared');
  await fs.mkdir(app, {recursive:true});
  await fs.writeFile(path.join(app, 'Launcher'), 'app executable');
  await fs.mkdir(path.join(vanilla, 'Content'), {recursive:true});
  await fs.mkdir(prepared);
  await fs.writeFile(path.join(vanilla, 'Terraria.exe'), 'original');
  await fs.writeFile(path.join(vanilla, 'Content/test.xnb'), 'asset');
  await fs.writeFile(path.join(prepared, 'tModLoader.dll'), 'prepared');
  const content = path.join(root, 'personal-content');
  await stageContent(vanilla, prepared, content);
  await assertGameFree(app);
  assert.equal(await fs.readFile(path.join(content, 'Terraria/Content/test.xnb'), 'utf8'), 'asset');
  assert.equal(await fs.readFile(path.join(content, 'tModLoader/tModLoader.dll'), 'utf8'), 'prepared');
  assert.equal(await fs.readFile(path.join(vanilla, 'Terraria.exe'), 'utf8'), 'original');
  assert.deepEqual(await fs.readdir(app), ['Launcher']);
});
test('refuses to package an accidentally embedded game payload', async t => {
  const root = await fs.mkdtemp(path.join(os.tmpdir(), 'ather-test-'));
  t.after(() => fs.rm(root, {recursive:true, force:true}));
  await fs.mkdir(path.join(root, 'nested'), {recursive:true});
  await fs.writeFile(path.join(root, 'nested/Terraria.exe'), 'game');
  await assert.rejects(assertGameFree(root), /Game content is not allowed/);
});
test('refuses symlinks in game content instead of copying files outside installation', async t => {
  const root = await fs.mkdtemp(path.join(os.tmpdir(), 'ather-test-'));
  t.after(() => fs.rm(root, {recursive:true, force:true}));
  await fs.mkdir(path.join(root, 'vanilla'));
  await fs.mkdir(path.join(root,'outside'));
  await fs.symlink(path.join(root,'outside'), path.join(root, 'vanilla/Content'),process.platform==='win32'?'junction':'dir');
  await assert.rejects(stageContent(path.join(root, 'vanilla'), path.join(root, 'prepared'), path.join(root, 'content')), /Symlink/);
});
test('IPA archive contains the app but no separately staged game files', {skip: process.platform !== 'darwin'}, async t => {
  const root = await fs.mkdtemp(path.join(os.tmpdir(), 'ather-zip-'));
  t.after(() => fs.rm(root, {recursive:true, force:true}));
  const payload = path.join(root, 'Payload');
  await fs.mkdir(path.join(payload, 'Launcher.app'), {recursive:true});
  await fs.writeFile(path.join(payload, 'Launcher.app/Launcher'), 'app');
  await fs.mkdir(path.join(root, 'personal-content/Terraria'), {recursive:true});
  await fs.writeFile(path.join(root, 'personal-content/Terraria/Terraria.exe'), 'private game');
  const ipa = path.join(root, 'personal.ipa');
  await run('/usr/bin/ditto', ['-c','-k','--sequesterRsrc','--keepParent',payload,ipa]);
  const unpacked = path.join(root, 'unpacked');
  await run('/usr/bin/ditto', ['-x','-k',ipa,unpacked]);
  assert.equal(await fs.readFile(path.join(unpacked,'Payload/Launcher.app/Launcher'),'utf8'),'app');
  await assertGameFree(path.join(unpacked, 'Payload/Launcher.app'));
  await assert.rejects(fs.access(path.join(unpacked, 'personal-content')));
});
test('clean copy excludes personal content at every depth and leaves originals intact', async t => {
  const root = await fs.mkdtemp(path.join(os.tmpdir(), 'ather-clean-'));
  t.after(()=>fs.rm(root,{recursive:true,force:true}));
  const source=path.join(root,'Steam'), output=path.join(root,'copy');
  const files = {
    'Terraria.exe':'game', 'FNA.dll':'framework', 'Content/Images/Tile.xnb':'texture',
    'Players/player.plr':'player', 'Worlds/world.wld':'world', 'Mods/custom.tmod':'mod',
    'ResourcePacks/pack.zip':'pack', 'ModConfigs/mod.json':'settings', 'config.json':'personal',
    'extra-user-folder/notes.txt':'extra', 'Content/Players/hidden.plr':'nested',
    'Content/ResourcePacks/pack.zip':'nested-pack', 'Content/Images/old.wld.bak':'backup',
    'Content/Mods/Mod.dll':'nested-mod'
  };
  for(const [relative,contents] of Object.entries(files)) {
    const file=path.join(source,relative); await fs.mkdir(path.dirname(file),{recursive:true}); await fs.writeFile(file,contents);
  }
  await copyCleanGame(source,output);
  for(const [relative,contents] of Object.entries(files)) {
    assert.equal(await fs.readFile(path.join(source,relative),'utf8'),contents);
    if(['Terraria.exe','FNA.dll','Content/Images/Tile.xnb'].includes(relative))
      assert.equal(await fs.readFile(path.join(output,relative),'utf8'),contents);
    else await assert.rejects(fs.access(path.join(output,relative)));
  }
});
test('both loader versions keep runtime files but exclude mods and worlds', async t => {
  const root = await fs.mkdtemp(path.join(os.tmpdir(), 'ather-clean-loader-'));
  t.after(()=>fs.rm(root,{recursive:true,force:true}));
  for(const folder of ['tModLoader','tModLoader-1.3']) {
    const input=path.join(root,folder), output=path.join(root,folder+'-copy');
    await fs.mkdir(path.join(input,'Worlds'),{recursive:true});
    await fs.writeFile(path.join(input,'.ral-tmodloader'),'profile');
    await fs.writeFile(path.join(input,'LegacyTextureStreaming.dll'),'runtime');
    await fs.writeFile(path.join(input,'Worlds/save.wld'),'save');
    await copyCleanGame(input,output,'prepared');
    assert.equal(await fs.readFile(path.join(output,'LegacyTextureStreaming.dll'),'utf8'),'runtime');
    await fs.access(path.join(output,'.ral-tmodloader'));
    await assert.rejects(fs.access(path.join(output,'Worlds')));
    assert.equal(await fs.readFile(path.join(input,'Worlds/save.wld'),'utf8'),'save');
  }
});
test('Legacy staging is self-contained and does not include an unsupported vanilla executable',async t=>{
  const root=await fs.mkdtemp(path.join(os.tmpdir(),'ather-legacy-stage-'));
  t.after(()=>fs.rm(root,{recursive:true,force:true}));
  const vanilla=path.join(root,'vanilla'),prepared=path.join(root,'prepared'),output=path.join(root,'ready');
  await fs.mkdir(vanilla);await fs.mkdir(prepared);
  await fs.writeFile(path.join(vanilla,'Terraria.exe'),'new unsupported vanilla');
  await fs.writeFile(path.join(prepared,'tModLoader.Legacy.exe'),'pinned prepared legacy');
  await stageContent(vanilla,prepared,output,'tModLoader-1.3');
  assert.deepEqual(await fs.readdir(output),['tModLoader-1.3']);
  assert.equal(await fs.readFile(path.join(vanilla,'Terraria.exe'),'utf8'),'new unsupported vanilla');
});
