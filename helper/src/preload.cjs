const {contextBridge, ipcRenderer} = require('electron');
contextBridge.exposeInMainWorld('helper', {
  state: () => ipcRenderer.invoke('state'),
  about: anchor => ipcRenderer.invoke('about',anchor),
  verifyPurchase: key => ipcRenderer.invoke('purchase-verify',key),
  privacy: enabled => ipcRenderer.invoke('privacy',enabled),
  choose: kind => ipcRenderer.invoke('choose', kind),
  openSteam: () => ipcRenderer.invoke('steam-open'),
  installSteamGames: acknowledged => ipcRenderer.invoke('steam-install', acknowledged),
  downloadCompatible: acknowledged => ipcRenderer.invoke('steam-depot', acknowledged),
  chooseResources: () => ipcRenderer.invoke('resources'),
  checkSteam: () => ipcRenderer.invoke('steam-check'),
  build: (versionId,compileSource=false) => ipcRenderer.invoke('build', versionId,compileSource),
  install: acknowledged => ipcRenderer.invoke('install', acknowledged),
  discard: () => ipcRenderer.invoke('discard'),
  answer: (id, value) => ipcRenderer.invoke('answer', id, value),
  cancel: () => ipcRenderer.invoke('cancel'),
  reveal: () => ipcRenderer.invoke('reveal'),
  link: name => ipcRenderer.invoke('link', name),
  onEvent: callback => {
    const listener = (_event, payload) => callback(payload);
    ipcRenderer.on('event', listener);
    return () => ipcRenderer.removeListener('event', listener);
  }
});
