const path=require('node:path');
module.exports={
  appId:'com.ather.helper',productName:'Ather2D',
  files:['src/**','ui/**','assets/**','licenses/**','package.json','README.md','THIRD_PARTY_NOTICES.md'],
  extraResources:[
    {from:path.join('sideload','target','release',process.platform==='win32'?'ather-sideload.exe':'ather-sideload'),to:process.platform==='win32'?'ather-sideload.exe':'ather-sideload'},
    {from:'runtime',to:'runtime'},
    {from:'../LICENSE',to:'LICENSE'}
  ],
  mac:{identity:null,icon:'assets/icon.png',category:'public.app-category.utilities',target:['dir']},
  win:{icon:'assets/icon.png',target:['nsis'],artifactName:'Ather2D-${version}-${arch}-setup.${ext}'},
  nsis:{oneClick:false,allowToChangeInstallationDirectory:true},
  linux:{icon:'assets/icon.png',target:['AppImage','deb'],category:'Utility',maintainer:'Ather2D maintainers',
    artifactName:'Ather2D-${version}-${arch}.${ext}'}
};
