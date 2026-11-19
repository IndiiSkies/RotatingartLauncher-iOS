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
    const child = spawn(command, args, {cwd, env: childEnv, shell: false, detached: process.platform !== 'win32'});
    const cancel = () => {
      try {
        if (process.platform !== 'win32') process.kill(-child.pid, 'SIGTERM');
        else child.kill();
      } catch { /* Process may already have exited. */ }
    };
    signal?.addEventListener('abort', cancel, {once: true});
    child.stdout.on('data', b => log(b.toString()));
    child.stderr.on('data', b => log(b.toString()));
    child.once('error', error => {signal?.removeEventListener('abort', cancel); reject(error);});
    child.once('close', code => {
      signal?.removeEventListener('abort', cancel);
      if (signal?.aborted) reject(Error('Operation cancelled'));
      else if (code === 0) resolve();
      else reject(Error(`${command} exited with code ${code}`));
    });
  });
}
module.exports = {run};
