const $ = id => document.getElementById(id);
let busy = false, ready = false, ipaReady = false, purchased=false,promptId;
function controls() {
  $('download').disabled = busy || !$('authenticated').checked;
  $('depot').disabled = busy || !$('authenticated').checked;
  $('build').disabled = busy || !ready || !purchased;
  $('install').disabled = busy || !ipaReady || !purchased || !$('anisette').checked;
  $('installReason').textContent = busy ? 'Wait for the current operation to finish.'
    : !ipaReady ? 'Complete step 2 to create the game-free IPA first. Check the build log if preparation failed.'
    : !$('anisette').checked ? 'Your IPA is ready. Check the authentication-provider acknowledgment above to enable installation.'
    : 'Ready. Connect and trust your iPhone, then start installation.';
  $('discard').hidden = !ipaReady;
  $('discard').disabled = busy;
  for (const id of ['steam', 'check', 'sourceFolder', 'steamFolder','resources']) $(id).disabled = busy;
  $('cancel').hidden = !busy;
  $('version').disabled = busy;
  $('sourceMode').disabled=busy;
  $('verify').disabled=busy;
  $('sourceFolder').hidden=!$('sourceMode').checked;$('sourcePath').hidden=!$('sourceMode').checked;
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
  if (type === 'buildCleared') {ipaReady=false;$('reveal').hidden=true;controls();}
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
$('about').onclick=()=>action(()=>window.helper.about(''));
for(const [id,anchor] of [['licenses','ThirdPartyLicenses'],['terms','Terms'],['privacy','Privacy']]) $(id).onclick=()=>action(()=>window.helper.about(anchor));
$('analytics').onchange=()=>action(()=>window.helper.privacy($('analytics').checked));
$('purchaseForm').onsubmit=event=>{event.preventDefault();const key=$('licenseKey').value;$('licenseKey').value='';action(async()=>{
  purchased=false;controls();const result=await window.helper.verifyPurchase(key);purchased=result.verified;
  $('purchaseStatus').textContent='Purchase verified for this session.';controls();
}).then(()=>{if(!purchased)$('purchaseStatus').textContent='Not verified. Check the key and try again.';});};
$('anisette').onchange = controls;
$('steam').onclick = () => action(() => window.helper.openSteam());
$('getSteam').onclick = () => action(() => window.helper.link('steam'));
$('iloader').onclick = () => action(() => window.helper.link('iloader'));
$('download').onclick = () => action(async () => append(await window.helper.installSteamGames($('authenticated').checked) + '\n'));
$('depot').onclick = () => action(async()=>append(await window.helper.downloadCompatible($('authenticated').checked)+'\n'));
$('resources').onclick = () => action(async()=>{const selected=await window.helper.chooseResources();if(selected){ready=true;$('games').textContent='Compatible Terraria resources selected: '+selected;controls();}});
$('check').onclick = () => action(async () => {
  const games = await window.helper.checkSteam();
  ready = !!games['105600']?.resources;
  $('games').textContent = `Compatible Terraria files: ${ready ? 'ready' : 'not found — use Get compatible files in Steam'} · tModLoader downloads from GitHub.`;
  controls();
});
$('sourceFolder').onclick = () => action(async () => {const state=await window.helper.choose('source');paths(state);if(state.changed) ipaReady = false;controls();});
$('steamFolder').onclick = () => action(async () => {const state=await window.helper.choose('steam');paths(state);if(state.changed) {ready = false;ipaReady = false;}controls();});
$('build').onclick = () => action(async () => {
  ipaReady = false; controls(); $('reveal').hidden = true; $('status').textContent = 'Building game-free IPA…';
  const file = await window.helper.build($('version').value,$('sourceMode').checked); ipaReady = true; $('reveal').hidden = false;
  $('status').textContent = 'IPA ready to sign'; append(file + '\n'); controls();
});
$('reveal').onclick = () => window.helper.reveal();
$('install').onclick = () => action(async () => { $('status').textContent = 'Installing app, then transferring games…'; await window.helper.install($('anisette').checked); $('status').textContent = 'App and games ready on iPhone'; });
$('discard').onclick = () => action(async()=>{await window.helper.discard();$('status').textContent='Build files deleted';});
$('cancel').onclick = () => action(() => window.helper.cancel());
$('promptCancel').onclick = () => { $('prompt').close(); $('promptValue').value = ''; action(() => window.helper.cancel()); };
$('prompt').addEventListener('cancel', () => { $('promptValue').value = ''; action(() => window.helper.cancel()); });
$('promptForm').onsubmit = event => {
  event.preventDefault(); const value = $('promptValue').value; $('promptValue').value = ''; $('prompt').close();
  action(() => window.helper.answer(promptId, value));
};
$('version').onchange = () => action(async()=>{await window.helper.discard();controls();});
$('sourceMode').onchange=()=>action(async()=>{await window.helper.discard();controls();});
action(async () => {
  const state = await window.helper.state(); paths(state);
  purchased=state.purchase.verified;$('analytics').checked=state.analyticsEnabled;
  for (const version of state.versions) {
    const option = document.createElement('option'); option.value = version.id; option.textContent = version.label; $('version').append(option);
  }
  $('platformHelp').textContent=state.platformHelp;
  $('sourceModeLabel').hidden=state.platform!=='darwin';
  controls();
});
