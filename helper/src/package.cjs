const fs=require('node:fs/promises');
const path=require('node:path');
const {run}=require('./process.cjs');
async function main() {
  const helper=path.resolve(__dirname,'..');
  for(const file of ['runtime/launcher.ipa','runtime/launcher-manifest.json','runtime/preparer/PrepareTModLoader.dll'])
    try {await fs.access(path.join(helper,file));} catch {throw Error('Missing runtime release assets. On macOS run npm run release:assets; on Windows/Linux obtain the runtime artifact from the macOS CI job.');}
  await run(process.execPath,[path.join(helper,'src/native-preparer.cjs')],{cwd:helper,log:s=>process.stdout.write(s)});
  await run('cargo',['build','--release','--locked','--manifest-path','sideload/Cargo.toml'],{cwd:helper,log:s=>process.stdout.write(s)});
  const cli=path.join(helper,'node_modules/electron-builder/out/cli/cli.js');
  await run(process.execPath,[cli,'--config','electron-builder.cjs',...(process.platform==='darwin'?['--mac','dir']:process.platform==='win32'?['--win']:['--linux'])],
    {cwd:helper,log:s=>process.stdout.write(s)});
}
main().catch(error=>{console.error(error.message);process.exitCode=1;});
