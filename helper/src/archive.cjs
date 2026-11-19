const fs = require('node:fs/promises');
const {createWriteStream} = require('node:fs');
const path = require('node:path');
const {pipeline} = require('node:stream/promises');
const yauzl = require('yauzl');
const yazl = require('yazl');
function open(file) {return new Promise((resolve,reject)=>yauzl.open(file,{lazyEntries:true,autoClose:false},(e,z)=>e?reject(e):resolve(z)));}
function safeName(name) {
  if(!name || /[<>"|?*]/.test(name) || name.includes('//') || name.includes('\\') || name.includes(':') || name.includes('\0') || name.startsWith('/') || name.split('/').some(p=>p==='..' || p==='.') || name.split('/').some(p=>/[. ]$/.test(p)))
    throw Error('Unsafe archive entry');
  for(const component of name.split('/')) if(/^(?:con|prn|aux|nul|com[1-9]|lpt[1-9])(?:\.|$)/i.test(component)) throw Error('Unsafe Windows archive name');
  return name;
}
async function entries(zip) {
  const result=[],seen=new Set();let bytes=0;
  await new Promise((resolve,reject)=>{
    zip.on('error',reject);zip.on('end',resolve);
    zip.on('entry',entry=>{
      try {
        safeName(entry.fileName);
        const mode=entry.externalFileAttributes>>>16;
        if((mode&0xf000)===0xa000) throw Error('Symlink archive entry is not allowed');
        const key=entry.fileName.replace(/\/$/,'').toLowerCase();
        if(seen.has(key)) throw Error('Duplicate archive path');
        seen.add(key);bytes+=entry.uncompressedSize;
        if(bytes>2*1024**3 || result.length>=100000) throw Error('Archive exceeds safety limits');
        result.push(entry);zip.readEntry();
      } catch(e) {reject(e);}
    });zip.readEntry();
  });
  return result;
}
function stream(zip,entry) {return new Promise((resolve,reject)=>zip.openReadStream(entry,(e,s)=>e?reject(e):resolve(s)));}
async function extractZip(file,directory,{signal}={}) {
  const zip=await open(file);
  try {
    const files=await entries(zip); // validate the entire archive before writing
    await fs.mkdir(directory,{recursive:true});
    for(const entry of files) {
      signal?.throwIfAborted();
      const target=path.join(directory,...entry.fileName.split('/'));
      if(entry.fileName.endsWith('/')) {await fs.mkdir(target,{recursive:true});continue;}
      await fs.mkdir(path.dirname(target),{recursive:true});
      await pipeline(await stream(zip,entry),createWriteStream(target,{flags:'wx',mode:0o600}),{signal});
    }
  } finally {zip.close();}
}
async function readIpa(file) {
  const zip=await open(file);
  try {
    const files=await entries(zip);
    if(files.some(e=>e.fileName.split('/').some(p=>p==='BundledGames' || /^(Terraria|tModLoader)(\.|$)/i.test(p))))
      throw Error('The supplied IPA contains game content. A game-free launcher IPA is required.');
    const infos=files.filter(e=>/^Payload\/[^/]+\.app\/Info.plist$/.test(e.fileName));
    if(infos.length!==1 || infos[0].uncompressedSize>2*1024*1024) throw Error('Invalid launcher IPA layout');
    const chunks=[];for await(const b of await stream(zip,infos[0])) chunks.push(b);
    const data=Buffer.concat(chunks);
    const info=data.subarray(0,6).toString()==='bplist' ? require('bplist-parser').parseBuffer(data)[0] : require('plist').parse(data.toString('utf8'));
    const bundleId=info.CFBundleIdentifier;
    if(typeof bundleId!=='string' || !/^[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+$/.test(bundleId)) throw Error('Invalid IPA bundle identifier');
    return {bundleId};
  } finally {zip.close();}
}
async function archivePayload(payload,output,{signal}={}) {
  const zip=new yazl.ZipFile();
  async function add(directory,prefix) {
    for(const item of await fs.readdir(directory,{withFileTypes:true})) {
      signal?.throwIfAborted();
      const local=path.join(directory,item.name),remote=`${prefix}/${item.name}`;
      if(item.isSymbolicLink()) throw Error('Symlink app payload is not supported');
      if(item.isDirectory()) {zip.addEmptyDirectory(remote);await add(local,remote);}
      else if(item.isFile()) {const stat=await fs.stat(local);zip.addFile(local,remote,{mode:stat.mode});}
    }
  }
  const writing=pipeline(zip.outputStream,createWriteStream(output,{flags:'wx'}),{signal});
  // A destination error can occur while directory traversal is still pending.
  // Attach a handler immediately; the awaited promise below still rejects.
  writing.catch(()=>{});
  try {await add(payload,'Payload');zip.end();await writing;}
  catch(e) {zip.outputStream.destroy(e);await writing.catch(()=>{});throw e;}
}
module.exports={safeName,extractZip,readIpa,archivePayload};
