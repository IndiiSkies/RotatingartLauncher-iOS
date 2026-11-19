const {BrowserWindow,session}=require('electron');
const INFO='https://ather2d.com/info';
const EVENTS=new Set(['app_open','prepare_complete','install_complete']);
function firstParty(url){try{return new URL(url).origin==='https://ather2d.com';}catch{return false;}}
function createRemote({parent,url,hidden=false,partition}) {
  const remoteSession=session.fromPartition(partition);
  remoteSession.setPermissionRequestHandler((_contents,_permission,callback)=>callback(false));
  remoteSession.setPermissionCheckHandler(()=>false);
  remoteSession.on('will-download',event=>event.preventDefault());
  const view=new BrowserWindow({parent,width:900,height:760,show:!hidden,title:'About Ather2D',
    webPreferences:{session:remoteSession,contextIsolation:true,nodeIntegration:false,sandbox:true,webviewTag:false}});
  view.webContents.setWindowOpenHandler(()=>({action:'deny'}));
  for(const event of ['will-navigate','will-redirect']) view.webContents.on(event,(e,target)=>{if(!firstParty(target))e.preventDefault();});
  void view.loadURL(url).catch(()=>{});
  return view;
}
let about,analytics;
function openAbout(parent,anchor='') {
  if(!['','ThirdPartyLicenses','Terms','Privacy'].includes(anchor)) throw Error('Unknown information section');
  if(about&&!about.isDestroyed()){about.focus();void about.loadURL(INFO+(anchor?'#'+anchor:''));return;}
  about=createRemote({parent,url:INFO+(anchor?'#'+anchor:''),partition:'ather2d-about'});
}
function stopAnalytics(){if(analytics&&!analytics.isDestroyed())analytics.destroy();analytics=undefined;}
function track(parent,event,enabled){
  if(!enabled || !EVENTS.has(event))return;
  if(analytics&&!analytics.isDestroyed())analytics.destroy();
  // Google tag runs only in an isolated, ephemeral web session. No app preload,
  // local paths, credentials, license keys or signer messages reach this page.
  analytics=createRemote({parent,url:'https://ather2d.com/app-analytics#'+event,hidden:true,partition:'ather2d-analytics'});
}
module.exports={openAbout,track,stopAnalytics};
