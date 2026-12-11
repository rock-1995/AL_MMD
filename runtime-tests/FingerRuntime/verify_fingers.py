import json,sys,struct,math
from pathlib import Path
import numpy as np
sys.stdout.reconfigure(encoding='utf-8')
def load_motion(path):
 data=path.read_bytes();offset=50 if b'0002' in data[:30] else 40
 count=struct.unpack_from('<I',data,offset)[0]
 dtype=np.dtype([('name','S15'),('frame','<u4'),('p','<f4',(3,)),('q','<f4',(4,)),('curve','u1',(64,))])
 keys=np.frombuffer(data,dtype=dtype,offset=offset+4,count=count)
 tracks={}
 for name in np.unique(keys['name']):
  track=keys[keys['name']==name];track=track[np.argsort(track['frame'],kind='stable')]
  tracks[bytes(name).split(b'\0')[0].decode('cp932')]=track
 return tracks,None

base=Path(sys.argv[1]) if len(sys.argv)>1 else Path(__file__).parent/'finger-player/results'
def unit(q):return q/np.linalg.norm(q,axis=-1,keepdims=True)
def inv(q):return unit(q)*[-1,-1,-1,1]
def mul(q,r):
 a,w=q[...,:3],q[...,3:];b,z=r[...,:3],r[...,3:]
 return np.concatenate((w*b+z*a+np.cross(a,b),w*z-np.sum(a*b,axis=-1,keepdims=True)),axis=-1)
def angle(q,r):
 d=unit(mul(inv(q),r));return np.degrees(2*np.arctan2(np.linalg.norm(d[...,:3],axis=-1),np.abs(d[...,3])))
def read(version,sex,song):
 root=base/version;stem=f'sex{sex}-song{song}'
 raw=(root/(stem+'.bin')).read_bytes();samples,bones,step=struct.unpack_from('<iif',raw)
 data=np.frombuffer(raw,dtype='<f4',offset=12).reshape(samples,bones,7).astype(float)
 names=json.loads((root/(stem+'-names.json')).read_text())
 rest=json.loads((root/(stem+'-rest.json')).read_text());rest=np.array([b['Q'] for b in rest])
 return names,rest,data,step

report={'build':'0.4.25.3','checks':[],'actual_motion':[]}
def check(ok,label,**details):
 report['checks'].append(dict(pass_=bool(ok),label=label,**details))
 print(('PASS ' if ok else 'FAIL ')+label+' '+json.dumps(details,ensure_ascii=False))
 if not ok: raise AssertionError(label)
finger=lambda n:any(('cf_j_'+f) in n for f in ('index','middle','ring','little'))
tracks,_=load_motion(Path(r'E:\mmd\02_Conqueror\motion.vmd'))
for sex in (1,0):
 for song in range(3):
  names,rest,old,step=read('0.4.25.2',sex,song)
  nn,nrest,new,nstep=read('0.4.25.3',sex,song)
  norm=np.linalg.norm(new[:,:,:4],axis=-1)
  check(np.isfinite(new).all() and np.max(np.abs(norm-1))<1e-4,f'finite normalized playback sex={sex} song={song}',max_norm_error=float(np.max(np.abs(norm-1))))
  check(names==nn and old.shape==new.shape and step==nstep,f'identical sampling sex={sex} song={song}',samples=len(new),bones=len(names))
  check(angle(rest,nrest).max()<.01,f'identical native rest sex={sex} song={song}',max_degrees=float(angle(rest,nrest).max()))
  other=[i for i,n in enumerate(names) if not finger(n)]
  err=angle(old[:,other,:4],new[:,other,:4]);pe=np.linalg.norm(old[:,other,4:]-new[:,other,4:],axis=-1)
  check(err.max()<.05 and pe.max()<2e-5,f'unchanged body, wrist and thumb sex={sex} song={song}',rotation_max_deg=float(err.max()),position_max_units=float(pe.max()))
  fingers=[i for i,n in enumerate(names) if finger(n)]
  if song==0:
   for frame in (0,120):
    ix=int(frame/step)
    check(angle(old[ix,:,:4],new[ix,:,:4]).max()<.05 and np.linalg.norm(old[ix,:,4:]-new[ix,:,4:],axis=-1).max()<2e-5,f'unchanged open hand sex={sex} frame={frame}')
   for frame,degrees in ((30,90),(60,110),(90,45)):
    ix=int(frame/step);delta=mul(inv(rest[fingers]),new[ix,fingers,:4]);old_delta=mul(inv(rest[fingers]),old[ix,fingers,:4])
    expected=np.array([0,0,math.sin(math.radians(degrees)/2),math.cos(math.radians(degrees)/2)])
    error=angle(delta,expected);old_error=angle(old_delta,expected)
    check(error.max()<.05,f'pure local joint flexion sex={sex} degrees={degrees}',max_error_deg=float(error.max()),previous_error_deg=float(old_error.max()))
  if song==1:
   for side,jp in (('L','左'),('R','右')):
    c,s=math.cos(math.radians(35)),math.sin(math.radians(35))
    # Columns: native-compatible shaft, splay axis, curl axis in converted MMD space.
    source=np.array([[-c,s,0],[-s,-c,0],[0,0,1]]) if side=='L' else np.array([[-c,s,0],[s,c,0],[0,0,-1]])
    maximum=0;count=0
    for en,j in (('index','人指'),('middle','中指'),('ring','薬指'),('little','小指')):
     for joint in range(1,4):
      name=f'cf_j_{en}0{joint}_{side}';idx=names.index(name);track=tracks[jp+j+'０１２３'[joint]]
      valid=track['frame']*2<len(new);track=track[valid];frames=track['frame'].astype(int)*2
      q=unit(track['q'].astype(float)*[-1,1,-1,1]);expected=np.concatenate((q[:,:3]@source,q[:,3:]),axis=1)
      observed=mul(inv(rest[idx]),new[frames,idx,:4]);error=angle(observed,expected)
      maximum=max(maximum,float(error.max()));count+=len(frames)
      if joint>1:
       ix=4440;oq=unit(mul(inv(rest[idx]),old[ix,idx,:4]));nq=unit(mul(inv(rest[idx]),new[ix,idx,:4]))
       report['actual_motion'].append(dict(sex=sex,bone=name,frame=2220,old_shaft_twist_deg=float(np.degrees(2*np.arctan2(oq[0],oq[3]))),new_shaft_twist_deg=float(np.degrees(2*np.arctan2(nq[0],nq[3])))))
    check(maximum<.06,f'authored full rotations at real VMD keys sex={sex} side={side}',keys=count,max_error_degrees=maximum)
for version in ('0.4.25.2','0.4.25.3'):
 log=(base/version/'checks.txt').read_text()
 check('ALL PASS' in log and 'FAIL' not in log,f'Unity lifecycle and pose restoration {version}')
(Path(__file__).parent/'finger-verification.json').write_text(json.dumps(report,ensure_ascii=False,indent=2),encoding='utf-8')
print('ALL REGRESSION CHECKS PASS')
