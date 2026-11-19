const path=require('node:path');
const crossTarget=process.env.ATHER_DIST_TARGET;
if(crossTarget && !['win32-x64','linux-x64'].includes(crossTarget)) throw Error('Invalid cross-build target');
const targetWindows=crossTarget?crossTarget==='win32-x64':process.platform==='win32';
const resources=process.env.ATHER_DIST_RESOURCES;
if(crossTarget && (!resources || !path.isAbsolute(resources))) throw Error('Cross-build requires an absolute native resource directory');
module.exports={
  appId:'com.ather.helper',productName:'Ather2D',
  files:['src/**','ui/**','assets/**','licenses/**','package.json','README.md','THIRD_PARTY_NOTICES.md'],
  extraResources:[
    {from:resources?path.join(resources,targetWindows?'ather-sideload.exe':'ather-sideload'):path.join('sideload','target','release',targetWindows?'ather-sideload.exe':'ather-sideload'),to:targetWindows?'ather-sideload.exe':'ather-sideload'},
    {from:resources?path.join(resources,'runtime'):'runtime',to:'runtime'},
    {from:'../LICENSE',to:'LICENSE'}
  ],
  mac:{identity:null,icon:'assets/icon.png',category:'public.app-category.utilities',target:['dir']},
  win:{icon:'assets/icon.png',target:['nsis'],artifactName:'Ather2D-${version}-${arch}-setup.${ext}'},
  nsis:{oneClick:false,allowToChangeInstallationDirectory:true},
  portable:{artifactName:'Ather2D-${version}-${arch}-portable.${ext}',useZip:true},
  linux:{icon:'assets/icon.png',target:['AppImage','deb'],category:'Utility',maintainer:'Ather2D maintainers',
    artifactName:'Ather2D-${version}-${arch}.${ext}'}
};
