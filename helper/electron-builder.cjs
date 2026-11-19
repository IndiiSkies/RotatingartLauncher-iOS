const path=require('node:path');
module.exports={
  appId:'com.ather.helper',productName:'Ather Helper',
  files:['src/**','ui/**','licenses/**','package.json','README.md','THIRD_PARTY_NOTICES.md'],
  extraResources:[
    {from:path.join('sideload','target','release',process.platform==='win32'?'ather-sideload.exe':'ather-sideload'),to:process.platform==='win32'?'ather-sideload.exe':'ather-sideload'},
    {from:'runtime',to:'runtime'},
    {from:'../LICENSE',to:'LICENSE'}
  ],
  mac:{identity:null,category:'public.app-category.utilities',target:['dir']},
  win:{target:['nsis'],artifactName:'Ather-Helper-${version}-${arch}-setup.${ext}'},
  nsis:{oneClick:false,allowToChangeInstallationDirectory:true},
  linux:{target:['AppImage','deb'],category:'Utility',maintainer:'Ather Helper maintainers',
    artifactName:'Ather-Helper-${version}-${arch}.${ext}'}
};
