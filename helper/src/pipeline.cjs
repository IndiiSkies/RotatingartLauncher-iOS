const fs = require('node:fs/promises');
const path = require('node:path');
const {run} = require('./process.cjs');
const {createHash} = require('node:crypto');
const {createReadStream} = require('node:fs');

async function hash(file) {
  const h = createHash('sha256');
  for await (const block of createReadStream(file)) h.update(block);
  return h.digest('hex');
}
async function copyTree(source, destination) {
  await fs.mkdir(destination, {recursive: true});
  for (const entry of await fs.readdir(source, {withFileTypes: true})) {
    const from = path.join(source, entry.name), to = path.join(destination, entry.name);
    if (entry.isSymbolicLink()) throw Error(`Symlink in game content: ${from}. Use an unmodified Steam installation.`);
    if (entry.isDirectory()) await copyTree(from, to);
    else if (entry.isFile()) await fs.copyFile(from, to);
    else throw Error(`Unsupported content file: ${from}`);
  }
}
async function assertGameFree(app) {
  for (const entry of await fs.readdir(app, {withFileTypes: true})) {
    const file = path.join(app, entry.name);
    if (entry.name === 'BundledGames' || /^(Terraria|tModLoader)(\.|$)/i.test(entry.name))
      throw Error(`Game content is not allowed in the IPA: ${file}`);
    if (entry.isDirectory()) await assertGameFree(file);
  }
}
async function stageContent(vanilla, prepared, contentRoot) {
  await copyTree(vanilla, path.join(contentRoot, 'Terraria'));
  await copyTree(prepared, path.join(contentRoot, 'tModLoader'));
}
async function buildPersonalIpa({source, outputRoot, steam, log, signal, execute = run}) {
  if (process.platform !== 'darwin') throw Error('Compiling this iOS project requires macOS with Xcode. Windows/Linux builds are not supported.');
  const relativeOutput = path.relative(source, outputRoot);
  if (!relativeOutput || (!relativeOutput.startsWith('..' + path.sep) && !path.isAbsolute(relativeOutput)))
    throw Error('Build output must be outside the launcher source checkout.');
  const options = {log, signal};
  for (const [tool, args] of [['xcodebuild', ['-version']], ['dotnet', ['--version']], ['cmake', ['--version']], ['ninja', ['--version']]])
    await execute(tool, args, options);
  for (const file of ['RotatingArtLauncher.iOS.csproj', 'scripts/build-ios.sh', 'scripts/prepare-tmodloader/Program.cs'])
    await fs.access(path.join(source, file));
  if (!steam['105600'] || !steam['1281930']) throw Error('Install both games in Steam and wait for downloads to finish.');
  const vanilla = path.join(steam['105600'].directory, 'Terraria.app/Contents/Resources');
  await fs.access(path.join(vanilla, 'Terraria.exe'));
  await fs.access(path.join(vanilla, 'FNA.dll'));
  await fs.access(path.join(steam['1281930'].directory, 'tModLoader.dll'));
  await fs.mkdir(outputRoot, {recursive: true});
  const job = await fs.mkdtemp(path.join(outputRoot, 'personal-'));
  const prepared = path.join(job, 'prepared-tmodloader');
  const work = path.join(job, 'source');
  log('Copying launcher source into an isolated build directory…\n');
  // No source checkout mutation, credentials, cached builds, personal game
  // content or helper dependency tree are copied into the build snapshot.
  await fs.cp(source, work, {recursive: true, filter: file => {
    const relative = path.relative(source, file);
    return !relative.split(path.sep).some(p => ['.git', '.artifacts', 'bin', 'obj', 'helper', 'node_modules', 'dist'].includes(p));
  }});
  signal?.throwIfAborted();
  try {
    log('Preparing copies of the installed games; unsupported versions fail closed.\n');
    await execute('dotnet', ['run', '--project', path.join(work, 'scripts/prepare-tmodloader'), '-c', 'Release', '--',
      steam['1281930'].directory, vanilla, prepared], {...options, cwd: work});
    log('Compiling the unsigned device app…\n');
    const env = {...process.env};
    delete env.RAL_TERRARIA_EXE;
    await execute('/bin/bash', [path.join(work, 'scripts/build-ios.sh'), 'ios-arm64', '-p:EnableCodeSigning=false', '-p:BuildIpa=true'],
      {...options, cwd: work, env});
    const appParent = path.join(work, 'bin/Release/net10.0-ios/ios-arm64');
    const apps = (await fs.readdir(appParent, {withFileTypes: true})).filter(e => e.isDirectory() && e.name.endsWith('.app'));
    if (apps.length !== 1) throw Error('Expected exactly one compiled device .app.');
    const payload = path.join(job, 'package/Payload');
    await fs.mkdir(payload, {recursive: true});
    const app = path.join(payload, apps[0].name);
    await execute('/usr/bin/ditto', [path.join(appParent, apps[0].name), app], options);
    log('Verifying that the IPA contains no game payload…\n');
    await assertGameFree(app);
    await fs.rm(path.join(app, '_CodeSignature'), {recursive: true, force: true});
    await fs.rm(path.join(app, 'embedded.mobileprovision'), {force: true});
    let bundleId = '';
    await execute('/usr/libexec/PlistBuddy', ['-c', 'Print :CFBundleIdentifier', path.join(app, 'Info.plist')],
      {signal, log: text => {bundleId += text;}});
    bundleId = bundleId.trim();
    if (!/^[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+$/.test(bundleId)) throw Error('Invalid compiled bundle identifier.');
    const contentRoot = path.join(job, 'personal-content');
    await stageContent(vanilla, prepared, contentRoot);
    const ipa = path.join(job, 'Ather-game-free-unsigned.ipa');
    await execute('/usr/bin/ditto', ['-c', '-k', '--sequesterRsrc', '--keepParent', payload, ipa], options);
    const receipt = {createdAt: new Date().toISOString(), personalBuild: true, gameContentInIpa: false, bundleId,
      steamBuilds: Object.fromEntries(Object.entries(steam).map(([id, game]) => [id, game.buildId])),
      ipaSha256: await hash(ipa), signing: 'unsigned; sign game-free IPA, install, then transfer personal content over USB'};
    await fs.writeFile(path.join(job, 'receipt.json'), JSON.stringify(receipt, null, 2));
    log('Game-free IPA and separate personal content ready.\n');
    return {ipa, contentRoot, bundleId};
  } catch (e) {
    await fs.writeFile(path.join(job, 'FAILED.txt'), 'Build failed. Partial output must not be installed.\n');
    throw e;
  }
}
module.exports = {buildPersonalIpa, assertGameFree, stageContent, copyTree, hash};
