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
async function findFiles(root, predicate) {
  const result = [];
  for (const entry of await fs.readdir(root, {withFileTypes: true})) {
    const file = path.join(root, entry.name);
    if (entry.isDirectory()) result.push(...await findFiles(file, predicate));
    else if (entry.isFile() && predicate(file)) result.push(file);
  }
  return result;
}
async function mergeApp(app, vanilla, prepared) {
  const bundled = path.join(app, 'BundledGames');
  await fs.rm(bundled, {recursive: true, force: true});
  await copyTree(vanilla, path.join(bundled, 'Terraria'));
  await copyTree(prepared, path.join(bundled, 'tModLoader'));
  // Any previous signature is invalid after merging. The signing bridge signs
  // the final app, never the pre-merge archive.
  await fs.rm(path.join(app, '_CodeSignature'), {recursive: true, force: true});
  await fs.rm(path.join(app, 'embedded.mobileprovision'), {force: true});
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
    log('Merging personal game files into the app before signing…\n');
    await mergeApp(app, vanilla, prepared);
    const ipa = path.join(job, 'Ather-personal-unsigned.ipa');
    await execute('/usr/bin/ditto', ['-c', '-k', '--sequesterRsrc', '--keepParent', payload, ipa], options);
    const receipt = {createdAt: new Date().toISOString(), personalBuild: true,
      steamBuilds: Object.fromEntries(Object.entries(steam).map(([id, game]) => [id, game.buildId])),
      ipaSha256: await hash(ipa), signing: 'unsigned; sign final merged IPA before installation'};
    await fs.writeFile(path.join(job, 'receipt.json'), JSON.stringify(receipt, null, 2));
    log('Personal IPA ready. Sign and install it in the next step.\n');
    return ipa;
  } catch (e) {
    await fs.writeFile(path.join(job, 'FAILED.txt'), 'Build failed. Partial output must not be installed.\n');
    throw e;
  }
}
module.exports = {buildPersonalIpa, mergeApp, copyTree, hash};
