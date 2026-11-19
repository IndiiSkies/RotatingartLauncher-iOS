const {contextBridge, ipcRenderer} = require('electron');
contextBridge.exposeInMainWorld('helper', {
  state: () => ipcRenderer.invoke('state'),
  choose: kind => ipcRenderer.invoke('choose', kind),
  openSteam: () => ipcRenderer.invoke('steam-open'),
  installSteamGames: acknowledged => ipcRenderer.invoke('steam-install', acknowledged),
  checkSteam: () => ipcRenderer.invoke('steam-check'),
  build: versionId => ipcRenderer.invoke('build', versionId),
  install: acknowledged => ipcRenderer.invoke('install', acknowledged),
  transfer: () => ipcRenderer.invoke('transfer'),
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
