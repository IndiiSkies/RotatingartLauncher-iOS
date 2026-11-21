#!/usr/bin/env python3
"""Azure Artifact Signing with an existing Azure CLI session. No secrets in arguments."""
import argparse,hashlib,json,os,shutil,subprocess,tempfile,urllib.request
from pathlib import Path
ROOT=Path(__file__).resolve().parents[3];N=ROOT/'helper/native';D=N/'dist'
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def main():
 p=argparse.ArgumentParser();p.add_argument('--account',required=True);p.add_argument('--profile',required=True);p.add_argument('--tenant',required=True);a=p.parse_args()
 token=subprocess.check_output(['az','account','get-access-token','--tenant',a.tenant,'--resource','https://codesigning.azure.net','--query','accessToken','-o','tsv'],text=True).strip();env=os.environ.copy();env['ATHER_SIGNING_TOKEN']=token
 runtime=N/'build/resources/win-x64';files=[D/'Ather2D-windows-x64.exe',runtime/'ather-sideload.exe',runtime/'runtime/preparer/PrepareTModLoader.exe']
 with tempfile.TemporaryDirectory(prefix='ather-native-windows-sign-') as temp:
  temp=Path(temp);data=urllib.request.urlopen('https://www.microsoft.com/pkiops/certs/microsoft%20identity%20verification%20root%20certificate%20authority%202020.crt').read()
  assert hashlib.sha256(data).hexdigest()=='5367f20c7ade0e2bca790915056d086b720c33c1fa2a2661acf787e3292e1270'
  (temp/'root.der').write_bytes(data);subprocess.run(['openssl','x509','-inform','DER','-in',str(temp/'root.der'),'-out',str(temp/'root.pem')],check=True)
  reports={}
  for i,file in enumerate(files):
   candidate=temp/f'{i}.exe';shutil.copy2(file,candidate)
   subprocess.run(['jsign','--storetype','TRUSTEDSIGNING','--keystore','eus.codesigning.azure.net','--storepass','env:ATHER_SIGNING_TOKEN','--alias',a.account+'/'+a.profile,'--alg','SHA-256','--tsaurl','http://timestamp.acs.microsoft.com','--tsmode','RFC3161','--name','Ather2D','--url','https://ather2d.com',str(candidate)],check=True,env=env)
   r=subprocess.run(['osslsigncode','verify','-CAfile',str(temp/'root.pem'),'-TSA-CAfile',str(temp/'root.pem'),'-in',str(candidate)],capture_output=True,text=True,check=True)
   assert 'Timestamp Server Signature verification: ok' in r.stdout and 'Signature verification: ok' in r.stdout
   reports[file.name]={'sha256':sha(candidate),'verification':r.stdout+r.stderr};shutil.copy2(candidate,file)
  path=runtime/'runtime/launcher-manifest.json';m=json.loads(path.read_text());m['preparerHostSha256']=sha(runtime/'runtime/preparer/PrepareTModLoader.exe');path.write_text(json.dumps(m,indent=2))
  (D/'Windows-SIGNING.json').write_text(json.dumps(reports,indent=2));print('Signed and verified all three Windows entry executables.')
if __name__=='__main__':main()
