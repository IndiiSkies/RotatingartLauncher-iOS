const {app} = require('electron');
const fs = require('node:fs/promises');
const assert = require('node:assert/strict');
const path = require('node:path');
const os = require('node:os');
const profile = path.join(os.tmpdir(), `ather-electron-smoke-${process.pid}`);
app.setPath('userData', profile);
const deadline = setTimeout(() => {console.error('UI test timed out'); app.exit(1);}, 20000);
app.on('web-contents-created', (_event, contents) => {
  const failures = [];
  contents.on('preload-error', (_event, _file, error) => failures.push(error.message));
  contents.on('did-finish-load', async () => {
    try {
      const state = await contents.executeJavaScript(`(async () => {
        const state = await window.helper.state();
        document.getElementById('authenticated').click();
        return {state, downloadEnabled: !document.getElementById('download').disabled,
          buildDisabled: document.getElementById('build').disabled,
          installDisabled: document.getElementById('install').disabled,
          installReason: document.getElementById('installReason').textContent,
          versions: Array.from(document.getElementById('version').options).map(o=>o.value),
          title: document.querySelector('h1').textContent};
      })()`);
      assert.equal(state.title, 'Your games. Your iPhone.');
      assert.equal(state.downloadEnabled, true);
      assert.equal(state.buildDisabled, true);
      assert.equal(state.installDisabled, true);
      assert.match(state.installReason, /Complete step 2/);
      assert.equal(state.state.platform, process.platform);
      assert.deepEqual(state.versions, ['modern','legacy']);
      assert.deepEqual(failures, []);
      assert.equal(await contents.executeJavaScript('document.title'),'Ather2D');
      assert.equal(state.state.purchase.verified,false);
      assert.equal(state.state.analyticsEnabled,false);
      const guard=await contents.executeJavaScript(`window.helper.build('legacy').then(()=>false,e=>e.message.includes('Verify your Ather2D'))`);
      assert.equal(guard,true,'main process rejects unpaid builds even when UI controls are bypassed');
      // Exercise the actual Electron Node runtime's XML/binary plist loading,
      // not only the system Node version used by unit tests.
      const bundledIpa=path.resolve(__dirname,'../runtime/launcher.ipa');
      try {await fs.access(bundledIpa);assert.match((await require('../src/archive.cjs').readIpa(bundledIpa)).bundleId,/\./);}
      catch(error) {if(error.code!=='ENOENT') throw error;}
      console.log('Electron UI loaded; isolated preload works; install/build are correctly gated.');
      try {
        const image = await contents.capturePage();
        await fs.writeFile(path.join(os.tmpdir(), 'ather-helper-smoke.png'), image.toPNG());
      } catch {console.log('Screenshot unavailable from the window compositor.');}
      clearTimeout(deadline); app.exit(0);
    } catch (error) {console.error(error); clearTimeout(deadline); app.exit(1);}
  });
});
require('../src/main.cjs');
