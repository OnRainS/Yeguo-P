"""Run only against a disposable Pyxel document in an explicitly selected live session."""
import argparse
import hashlib
import json
from pathlib import Path
import struct
import subprocess
import time
import uuid
import zlib

parser=argparse.ArgumentParser()
parser.add_argument('--session',required=True,type=Path)
parser.add_argument('--output',required=True,type=Path)
args=parser.parse_args()
session=args.session
args.output.mkdir(parents=True,exist_ok=True)

def state(): return json.loads((session/'interface.json').read_text(encoding='utf-8'))
def send(command,argument='',error=False):
    request=uuid.uuid4().hex
    temp=session/'native-smoke.tmp'
    temp.write_text(request+'\n'+command+'\n'+argument+'\n',encoding='utf-8')
    temp.replace(session/'request.txt')
    for _ in range(150):
        time.sleep(.1)
        reply=(session/'state.txt').read_text(encoding='utf-8').splitlines()
        if len(reply)>=5 and reply[3]==request:
            assert bool(reply[4])==error,(command,reply[4])
            return state()
    raise TimeoutError(command)

def check(value,label):
    assert value,label
    print('PASS:',label,flush=True)

def pixels(path):
    raw=path.read_bytes()
    size,magic,count,w,h,depth=struct.unpack_from('<I5H',raw)
    assert magic==0xa5e0 and depth==32 and len(raw)==size
    offset=128
    frames=[]
    for f in range(count):
        n,magic,chunks,duration=struct.unpack_from('<I3H',raw,offset)
        assert magic==0xf1fa
        position=offset+16
        cels=[]
        for _ in range(chunks):
            length,kind=struct.unpack_from('<IH',raw,position)
            if kind==0x2005:
                payload=position+6
                layer,x,y,opacity,celtype=struct.unpack_from('<HhhBH',raw,payload)
                if celtype in (0,2):
                    cw,ch=struct.unpack_from('<HH',raw,payload+16)
                    image=raw[payload+20:position+length]
                    if celtype==2: image=zlib.decompress(image)
                    assert len(image)==cw*ch*4
                    cels.append((layer,x,y,cw,ch,opacity,hashlib.sha256(image).hexdigest()))
                else: raise AssertionError('Unexpected linked cel in test')
            position+=length
        frames.append((duration,cels))
        offset+=n
    return w,h,frames

before=state()
check(before['project'].startswith('Pyxel-') and before['frames']==8 and len(before['layers'])==1 and before['layers'][0]['userDataText'].startswith('yeguo-pyxel/1\n'),'explicit disposable Pyxel target')
doc=before['documentId']; layer=before['layers'][0]['id']; docs=len(before['documents'])
initial=send('save-document-as',str(args.output/'before.ase').encode().hex())
original=pixels(args.output/'before.ase')
undone=send('undo')
check(undone['frames']==1 and not undone['undoHistory'][0]['current']==False,'one undo restores pre-generation blank document')
redone=send('redo')
check(redone['frames']==8 and redone['layers'][0]['id']==layer,'redo restores same native layer and eight frames')
send('save-document-as',str(args.output/'redo.ase').encode().hex())
check(pixels(args.output/'redo.ase')==original,'undo/redo preserves exact pixels and durations')

source=Path(before['layers'][0]['userDataText'].split('\n',1)[1])
root=Path(__file__).resolve().parents[1]
python=root/'Tools/PyxelLab/.venv/Scripts/python.exe'
worker=root/'Tools/PyxelLab/worker.py'
response=subprocess.run([str(python),'-B',str(worker)],input=(json.dumps({'filename':str(source),'source':source.read_text(encoding='utf-8')})+'\n').encode(),stdout=subprocess.PIPE,check=True).stdout
length=struct.unpack_from('<I',response)[0];header=json.loads(response[4:4+length]);assert header['ok']
image=response[4+length:]

def package(data):
    job=uuid.uuid4().hex;prefix=session/('pyxel-'+job)
    prefix.with_suffix('.bin').write_bytes(data)
    prefix.with_suffix('.source').write_text(str(source).encode().hex(),encoding='utf-8')
    return job

binary=b'YGPX0001'+struct.pack('<4I',header['width'],header['height'],header['frames'],header['duration'])+image
baseline=state()
job=package(binary)
failed=send('commit-generated-frames',f'{doc} 0 {layer} {job}',True)
check(failed['editGeneration']==baseline['editGeneration'] and failed['undoHistory']==baseline['undoHistory'],'stale result rejected without changing history')
bad=package(binary[:-1]);failed=send('commit-generated-frames',f'0 0 0 {bad}',True)
check(len(failed['documents'])==docs and failed['undoHistory']==baseline['undoHistory'],'truncated package rejected before creating any document')
current=state(); applied=send('commit-generated-frames',f'{doc} {current["editGeneration"]} {layer} {job}')
check(len(applied['documents'])==docs and applied['documentId']==doc and applied['layers'][0]['id']==layer,'rerun updates same document and layer')
repeat=send('commit-generated-frames',f'{doc} {current["editGeneration"]} {layer} {job}')
check(repeat['editGeneration']==applied['editGeneration'] and repeat['undoHistory']==applied['undoHistory'],'duplicate job is idempotent')
send('save-document-as',str(args.output/'regenerated.ase').encode().hex())
check(pixels(args.output/'regenerated.ase')==original,'regeneration retains exact native pixels')
reopened=send('open-document',str(args.output/'regenerated.ase').encode().hex())
check(reopened['sprite']['width']==64 and reopened['frames']==8 and reopened['layers'][0]['userDataText'].startswith('yeguo-pyxel/1\n'),'ASE reopen preserves animation and script association')
(args.output/'result.json').write_text(json.dumps({'passed':True,'documentId':doc,'frames':8,'pixel_sha256':[frame[1][0][-1] for frame in original[2]]},indent=2),encoding='utf-8')
