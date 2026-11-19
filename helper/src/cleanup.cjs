const fs = require('node:fs/promises');
const path = require('node:path');
const os = require('node:os');
async function registerTemporary(job, temporary) {
  await fs.writeFile(path.join(temporary,'.ather-owned-temp'),path.resolve(job),{mode:0o600});
  await fs.writeFile(path.join(job,'.ather-temp.json'),JSON.stringify({temporary}),{mode:0o600});
}
async function cleanTemporary(job) {
  let temporary;
  try {({temporary}=JSON.parse(await fs.readFile(path.join(job,'.ather-temp.json'),'utf8')));}
  catch(e) {if(e.code === 'ENOENT') return; throw e;}
  try {
    const stat=await fs.lstat(temporary);
    const systemTemp=await fs.realpath(os.tmpdir());
    if (stat.isSymbolicLink() || !stat.isDirectory() || !path.basename(temporary).startsWith('ather-download-') ||
        await fs.realpath(path.dirname(temporary)) !== systemTemp ||
        await fs.readFile(path.join(temporary,'.ather-owned-temp'),'utf8') !== path.resolve(job))
      throw Error('Refusing to clean an unrecognized temporary directory.');
    await fs.rm(temporary,{recursive:true,force:true});
  } catch(e) {if(e.code !== 'ENOENT') throw e;}
  await fs.rm(path.join(job,'.ather-temp.json'),{force:true});
}
async function removeJob(root, job) {
  if (path.dirname(path.resolve(job)) !== path.resolve(root) || !path.basename(job).startsWith('personal-'))
    throw Error('Refusing to clean outside the helper build directory.');
  try {
    if ((await fs.lstat(root)).isSymbolicLink()) throw Error('Refusing to clean a linked build root.');
    if ((await fs.lstat(job)).isSymbolicLink()) throw Error('Refusing to follow a linked build job.');
    await cleanTemporary(job);
    await fs.rm(job,{recursive:true,force:true});
  } catch(e) {if(e.code !== 'ENOENT') throw e;}
}
async function pruneBuilds(userData) {
  const root=path.join(userData,'personal-builds');
  let entries;
  try {
    if ((await fs.lstat(root)).isSymbolicLink()) throw Error('Refusing to clean a linked build root.');
    entries=await fs.readdir(root,{withFileTypes:true});
  } catch(e) {if(e.code === 'ENOENT') entries=[]; else throw e;}
  for(const entry of entries) {
    if (!entry.isDirectory() || !entry.name.startsWith('personal-')) continue;
    const job=path.join(root,entry.name);
    let recognized=false;
    // Includes older generated jobs, but never unrelated directories or links.
    for(const marker of ['.ather-owned-job','receipt.json','FAILED.txt','source/RotatingArtLauncher.iOS.csproj']) {
      try {if((await fs.lstat(path.join(job,marker))).isFile()) recognized=true;} catch(e) {if(e.code!=='ENOENT') throw e;}
    }
    if(recognized) await removeJob(root,job);
  }
  await fs.rm(path.join(userData,'last-build.json'),{force:true});
  await fs.rm(path.join(userData,'last-build.json.partial'),{force:true});
}
module.exports={registerTemporary,cleanTemporary,removeJob,pruneBuilds};
