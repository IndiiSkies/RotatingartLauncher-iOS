const {spawn} = require('node:child_process');
const os = require('node:os');
function run(command, args, {cwd, env, signal, log = () => {}} = {}) {
  return new Promise((resolve, reject) => {
    if (signal?.aborted) return reject(Error('Operation cancelled'));
    const childEnv = {...(env || process.env)};
    // Finder-launched Electron apps don't inherit a login shell's Homebrew or
    // dotnet paths. No shell initialization files are evaluated.
    if (process.platform === 'darwin') childEnv.PATH = [...new Set([
      ...(childEnv.PATH || '').split(':').filter(Boolean), '/opt/homebrew/bin', '/usr/local/bin',
      `${os.homedir()}/.dotnet`, '/usr/bin', '/bin', '/usr/sbin', '/sbin'
    ])].join(':');
    const child = spawn(command, args, {cwd, env: childEnv, shell: false, windowsHide:true, detached: process.platform !== 'win32'});
    let forceKill;
    const cancel = () => {
      try {
        if (process.platform !== 'win32') process.kill(-child.pid, 'SIGTERM');
        else spawn('taskkill.exe',['/pid',String(child.pid),'/T','/F'],{windowsHide:true,stdio:'ignore'}).on('error',()=>child.kill());
      } catch { /* Process may already have exited. */ }
      forceKill=setTimeout(()=>{
        try {
          if(process.platform !== 'win32') process.kill(-child.pid,'SIGKILL');
          else child.kill('SIGKILL');
        } catch {}
      },1500);
      forceKill.unref();
    };
    signal?.addEventListener('abort', cancel, {once: true});
    child.stdout.on('data', b => log(b.toString()));
    child.stderr.on('data', b => log(b.toString()));
    child.once('error', error => {clearTimeout(forceKill);signal?.removeEventListener('abort', cancel); reject(error);});
    child.once('close', code => {
      signal?.removeEventListener('abort', cancel);
      clearTimeout(forceKill);
      if (signal?.aborted && process.platform !== 'win32') {
        try {process.kill(-child.pid,'SIGKILL');} catch {}
      }
      if (signal?.aborted) reject(Error('Operation cancelled'));
      else if (code === 0) resolve();
      else reject(Error(`${command} exited with code ${code}`));
    });
  });
}
module.exports = {run};
