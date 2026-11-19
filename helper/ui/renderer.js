const $ = id => document.getElementById(id);
let busy = false, ready = false, ipaReady = false, transferAvailable = false, promptId;
function controls() {
  $('download').disabled = busy || !$('authenticated').checked;
  $('build').disabled = busy || !ready;
  $('install').disabled = busy || !ipaReady || !$('anisette').checked;
  $('installReason').textContent = busy ? 'Wait for the current operation to finish.'
    : !ipaReady ? 'Complete step 2 to create the game-free IPA first. Check the build log if preparation failed.'
    : !$('anisette').checked ? 'Your IPA is ready. Check the authentication-provider acknowledgment above to enable installation.'
    : 'Ready. Connect and trust your iPhone, then start installation.';
  $('transfer').disabled = busy || !transferAvailable;
  $('transfer').hidden = !transferAvailable;
  for (const id of ['steam', 'check', 'sourceFolder', 'steamFolder']) $(id).disabled = busy;
  $('cancel').hidden = !busy;
  $('version').disabled = busy;
}
function append(text) { $('log').textContent = ($('log').textContent + text).slice(-80000); $('log').scrollTop = $('log').scrollHeight; }
async function action(fn) {
  try { return await fn(); }
  catch (e) { $('status').textContent = 'Needs attention'; append(`${e.message}\n`); }
}
function paths(state) { $('sourcePath').textContent = state.source || 'Select the launcher source checkout (the folder containing RotatingArtLauncher.iOS.csproj).'; $('steamPath').textContent = state.steamRoot; }
window.helper.onEvent(({type, value}) => {
  if (type === 'log') append(value);
  if (type === 'paths') paths(value);
  if (type === 'busy') { busy = value; controls(); }
  if (type === 'transferAvailable') {transferAvailable = value; controls();}
  if (type === 'promptClosed') { $('prompt').close(); $('promptValue').value = ''; }
  if (type === 'prompt') {
    promptId = value.id;
    $('promptTitle').textContent = value.title;
    $('promptMessage').textContent = value.message;
    $('promptValue').type = value.secret ? 'password' : 'text';
    $('promptValue').value = '';
    $('prompt').showModal(); $('promptValue').focus();
  }
});
$('authenticated').onchange = controls;
$('anisette').onchange = controls;
$('steam').onclick = () => action(() => window.helper.openSteam());
$('getSteam').onclick = () => action(() => window.helper.link('steam'));
$('iloader').onclick = () => action(() => window.helper.link('iloader'));
$('download').onclick = () => action(async () => append(await window.helper.installSteamGames($('authenticated').checked) + '\n'));
$('check').onclick = () => action(async () => {
  const games = await window.helper.checkSteam();
  ready = !!games['105600'];
  $('games').textContent = `Terraria: ${ready ? 'installed' : 'not ready'} · tModLoader downloads from the selected GitHub release.`;
  controls();
});
$('sourceFolder').onclick = () => action(async () => {const state=await window.helper.choose('source');paths(state);if(state.changed) ipaReady = false;controls();});
$('steamFolder').onclick = () => action(async () => {const state=await window.helper.choose('steam');paths(state);if(state.changed) {ready = false;ipaReady = false;}controls();});
$('build').onclick = () => action(async () => {
  ipaReady = false; transferAvailable = false; controls(); $('reveal').hidden = true; $('status').textContent = 'Building game-free IPA…';
  const file = await window.helper.build($('version').value); ipaReady = true; $('reveal').hidden = false;
  $('status').textContent = 'IPA ready to sign'; append(file + '\n'); controls();
});
$('reveal').onclick = () => window.helper.reveal();
$('install').onclick = () => action(async () => { $('status').textContent = 'Installing app, then transferring games…'; await window.helper.install($('anisette').checked); $('status').textContent = 'App and games ready on iPhone'; });
$('transfer').onclick = () => action(async () => { $('status').textContent = 'Transferring games to the same iPhone…'; await window.helper.transfer(); $('status').textContent = 'App and games ready on iPhone'; });
$('cancel').onclick = () => action(() => window.helper.cancel());
$('promptCancel').onclick = () => { $('prompt').close(); $('promptValue').value = ''; action(() => window.helper.cancel()); };
$('prompt').addEventListener('cancel', () => { $('promptValue').value = ''; action(() => window.helper.cancel()); });
$('promptForm').onsubmit = event => {
  event.preventDefault(); const value = $('promptValue').value; $('promptValue').value = ''; $('prompt').close();
  action(() => window.helper.answer(promptId, value));
};
$('version').onchange = () => {ipaReady = false; transferAvailable = false; $('reveal').hidden = true; controls();};
action(async () => {
  const state = await window.helper.state(); paths(state);
  for (const version of state.versions) {
    const option = document.createElement('option'); option.value = version.id; option.textContent = version.label; $('version').append(option);
  }
  if (state.buildReady) {
    $('version').value = state.versionId;
    ipaReady = true; $('reveal').hidden = false; $('status').textContent = 'Previous build restored — ready to sign';
  }
  if (state.platform !== 'darwin') $('status').textContent = 'A Mac is required to compile the iOS app'; controls();
});
