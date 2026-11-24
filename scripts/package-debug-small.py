#!/usr/bin/env python3
"""Create a private, audio-downsampled copy of an existing debug IPA.
Does not download game content or alter the original IPA. Re-sign the output app
before making an IPA; game audio and artwork must not enter source distributions.
"""
import argparse, concurrent.futures, hashlib, json, pathlib, shutil, struct, subprocess, tempfile, zipfile
COEFFICIENTS=[(256,0),(512,-256),(0,0),(192,64),(240,0),(460,-208),(392,-232)]
def wav(fmt,data,frames=None):
 chunks=b'fmt '+struct.pack('<I',len(fmt))+fmt
 if len(fmt)&1:chunks+=b'\0'
 if frames is not None:chunks+=b'fact'+struct.pack('<II',4,frames)
 chunks+=b'data'+struct.pack('<I',len(data))+data
 if len(data)&1:chunks+=b'\0'
 return b'RIFF'+struct.pack('<I',len(chunks)+4)+b'WAVE'+chunks
def chunks(w):
 assert w[:4]==b'RIFF' and w[8:12]==b'WAVE'
 result={};p=12
 while p+8<=len(w):
  tag=w[p:p+4];n=struct.unpack_from('<I',w,p+4)[0];p+=8
  if tag==b'data' and n==0xffffffff:n=len(w)-p # FFmpeg's non-seekable WAV output.
  assert p+n<=len(w);result[tag]=w[p:p+n];p+=n+(n&1)
 return result
def convert(data,options):
 return subprocess.run(['ffmpeg','-v','error','-threads','1',*options],input=data,capture_output=True,check=True).stdout
def bank_wave(entry,body):
 flags,fmt,offset,length,start,loop=entry
 tag=fmt&3;channels=(fmt>>2)&7;rate=(fmt>>5)&0x3ffff
 assert tag==2 and channels in (1,2),'Expected MS ADPCM music'
 align=(((fmt>>23)&255)+22)*channels;spb=(align//channels-6)*2
 wf=struct.pack('<HHIIHHH',2,channels,rate,rate*align//spb,align,4,32)+struct.pack('<HH',spb,7)+b''.join(struct.pack('<hh',*c) for c in COEFFICIENTS)
 return wav(wf,body[offset:offset+length],flags>>4),rate

def downsample_bank(path,rate,workers):
 old=path.read_bytes();assert old[:4]==b'WBND' and struct.unpack_from('<II',old,4)==(46,44)
 segments=[struct.unpack_from('<II',old,12+i*8) for i in range(5)]
 data_start,data_length=segments[4];bank_offset=segments[0][0];flags,count=struct.unpack_from('<II',old,bank_offset)
 metadata_size,name_size,alignment=struct.unpack_from('<III',old,bank_offset+72)
 assert not flags&0x20000 and metadata_size==24 and segments[2][1]==0 and segments[3][1]==0,'Unsupported bank layout'
 assert data_start+data_length<=len(old) and alignment>0
 entries=[struct.unpack_from('<6I',old,segments[1][0]+24*i) for i in range(count)]
 body=memoryview(old)[data_start:data_start+data_length]
 def one(entry):
  source,old_rate=bank_wave(entry,body);target=min(rate,old_rate)
  encoded=convert(source,['-i','pipe:0','-map_metadata','-1','-ar',str(target),'-ac','1','-c:a','adpcm_ms','-block_size','64','-f','wav','pipe:1'])
  parts=chunks(encoded);fmt=parts[b'fmt '];tag,ch,sr,avg,align,bits=struct.unpack_from('<HHIIHH',fmt)
  assert (tag,ch,sr,bits)==(2,1,target,4) and align==64
  spb=struct.unpack_from('<H',fmt,18)[0];assert spb==(align-6)*2
  data=parts[b'data'];assert len(data)%align==0
  capacity=len(data)//align*spb;duration=round((entry[0]>>4)*target/old_rate)
  assert abs(capacity-duration)<=2*spb,(capacity,duration)
  start=round(entry[4]*target/old_rate)//spb*spb
  end=round((entry[4]+entry[5])*target/old_rate)//spb*spb
  length=max(0,min(end,capacity)-start) if entry[5] else 0
  assert start+length<=capacity
  # Decode every newly encoded track as an additional corruption check.
  check=wav(fmt,data,capacity)
  convert(check,['-i','pipe:0','-f','null','-'])
  mini=2|(1<<2)|(target<<5)|((align-22)<<23)
  return ((min(duration,capacity)<<4)|(entry[0]&15),mini,start,length),data
 new=bytearray(old[:data_start]);packed=bytearray()
 with concurrent.futures.ThreadPoolExecutor(max_workers=workers) as pool:
  for i,(meta,data) in enumerate(pool.map(one,entries)):
   offset=len(packed);assert offset%alignment==0
   f,fmt,start,loop=meta
   struct.pack_into('<6I',new,segments[1][0]+24*i,f,fmt,offset,len(data),start,loop)
   packed+=data;packed+=b'\0'*((-len(packed))%alignment)
   if (i+1)%20==0:print('Music tracks:',i+1,'/',count,flush=True)
 struct.pack_into('<II',new,12+4*8,data_start,len(packed));new+=packed;path.write_bytes(new)
 return {'tracks':count,'old_bytes':len(old),'new_bytes':len(new),'rate':rate,'channels':1}

def var(b,p):
 n=0;s=0
 while True:
  v=b[p];p+=1;n|=(v&127)<<s
  if v<128:return n,p
  s+=7

def sound_header(b):
 assert b[:3]==b'XNB' and not b[5]&0xc0,'Compressed XNB not supported'
 n,p=var(b,10)
 for _ in range(n):
  length,p=var(b,p);reader=b[p:p+length];p+=length+4;assert reader.endswith(b'SoundEffectReader')
 shared,p=var(b,p);reader,p=var(b,p);assert shared==0 and reader==1
 n=struct.unpack_from('<I',b,p)[0];p+=4;fmt=b[p:p+n];p+=n
 length=struct.unpack_from('<I',b,p)[0];p+=4
 return p,fmt,b[p:p+length],struct.unpack_from('<iii',b,p+length)

def downsample_sound(path,rate):
 b=path.read_bytes();p,fmt,data,(start,loop,duration)=sound_header(b)
 tag,channels,old_rate,avg,align,bits=struct.unpack_from('<HHIIHH',fmt)
 assert tag==1 and bits==16 and len(fmt)==18 and len(data)%(channels*2)==0
 target=min(rate,old_rate)
 out=convert(data,['-f','s16le','-ar',str(old_rate),'-ac',str(channels),'-i','pipe:0','-ar',str(target),'-ac','1','-c:a','pcm_s16le','-f','s16le','pipe:1'])
 if not out:return 0 # Preserve tiny sounds the resampler cannot represent.
 frames=len(out)//2;assert len(out)%2==0
 assert abs(frames/target-len(data)/(channels*2)/old_rate)<.01
 first=max(0,min(frames,round(start*target/old_rate)))
 length=max(0,min(frames-first,round(loop*target/old_rate)))
 wf=struct.pack('<HHIIHHH',1,1,target,target*2,2,16,0)
 result=bytearray(b[:p-4-len(fmt)-4]);result+=struct.pack('<I',len(wf))+wf+struct.pack('<I',len(out))+out+struct.pack('<iii',first,length,duration)
 struct.pack_into('<I',result,6,len(result));sound_header(result);path.write_bytes(result)
 return len(b)-len(result)

def main():
 p=argparse.ArgumentParser(description=__doc__);p.add_argument('ipa',type=pathlib.Path);p.add_argument('stage',type=pathlib.Path);p.add_argument('--rate',type=int,default=22050);p.add_argument('--workers',type=int,default=4);a=p.parse_args()
 assert 8000<=a.rate<=44100
 # Audio conversion must not perpetuate a mismatched Legacy runtime.
 with tempfile.TemporaryDirectory(prefix='ral-check-fna-') as checkdir:
  with zipfile.ZipFile(a.ipa) as z:
   name=next(n for n in z.namelist() if n.endswith('/BundledGames/tModLoader-1.3/FNA.dll'))
   check=pathlib.Path(checkdir)/'FNA.dll';check.write_bytes(z.read(name))
  test=pathlib.Path(__file__).resolve().parent/'test-legacy-textures/TestLegacyTextures.csproj'
  subprocess.run(['dotnet','run','--project',str(test),'-c','Release','--',str(check)],check=True)
 a.stage.mkdir(parents=True,exist_ok=False)
 with zipfile.ZipFile(a.ipa) as z:
  for i in z.infolist():
   n=i.filename
   if n.startswith('__MACOSX/') or n.endswith(('.pdb','.mdb')) or '/Assets/atherfna-icon-' in n:continue
   assert not pathlib.PurePosixPath(n).is_absolute() and '..' not in pathlib.PurePosixPath(n).parts
   z.extract(i,a.stage);mode=(i.external_attr>>16)&0o777
   if mode:(a.stage/n).chmod(mode)
 app=next((a.stage/'Payload').glob('*.app'));content=app/'BundledGames/tModLoader-1.3/Content'
 report={'music':downsample_bank(content/'Wave Bank.xwb',a.rate,a.workers)}
 sounds=sorted((content/'Sounds').rglob('*.xnb'));saved=0
 with concurrent.futures.ThreadPoolExecutor(max_workers=a.workers) as pool:
  for i,n in enumerate(pool.map(lambda path:downsample_sound(path,a.rate),sounds)):
   saved+=n
   if (i+1)%100==0:print('Sound effects:',i+1,'/',len(sounds),flush=True)
 report['sounds']={'count':len(sounds),'bytes_saved':saved};(a.stage/'conversion-report.json').write_text(json.dumps(report,indent=2)+'\n');print(json.dumps(report),flush=True)
if __name__=='__main__':main()
