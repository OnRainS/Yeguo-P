"""Native regression: only run against a disposable Pyxel fixture you created."""
import argparse
import json
from pathlib import Path
import time
import uuid

p=argparse.ArgumentParser();p.add_argument('--session',type=Path,required=True);p.add_argument('--output',type=Path,required=True);args=p.parse_args()
args.output.mkdir(parents=True,exist_ok=True)
def state():return json.loads((args.session/'interface.json').read_text(encoding='utf-8'))
def send(action,arg='',error=False):
    request=uuid.uuid4().hex;temp=args.session/'close-smoke.tmp';temp.write_text(request+'\n'+action+'\n'+arg+'\n',encoding='utf-8');temp.replace(args.session/'request.txt')
    for _ in range(100):
        time.sleep(.1);lines=(args.session/'state.txt').read_text(encoding='utf-8').splitlines()
        if len(lines)>=5 and lines[3]==request:
            assert bool(lines[4])==error,(action,lines[4]);return state()
    raise TimeoutError(action)
def check(value,label):assert value,label;print('PASS:',label,flush=True)
def close(s,discard=0,error=False):return send('close-document',f'{s["documentId"]} {s["editGeneration"]} {discard}',error)
s=state();assert s['project'].startswith('Pyxel-') and s['frames']==8
fixture=s['documentId'];others={d['id'] for d in s['documents'] if d['id']!=fixture}
original=s['documents']
refused=close(s,error=True);check(refused['documents']==original,'dirty document requires explicit save or discard')
refused=send('close-document',f'{fixture} 0 1',True);check(refused['documents']==original,'stale generation cannot close a document')
send('save-document-as',str(args.output/'fixture.ase').encode().hex())
new=send('new-document','8 8 0 0');newId=new['documentId'];clean=close(new)
check(newId not in {d['id'] for d in clean['documents']} and {fixture}|others=={d['id'] for d in clean['documents']},'closing a clean tab preserves every other document')
dirty=send('new-document','8 8 0 0');discardId=dirty['documentId'];dirty=send('layer-name','Disposable close fixture')
closed=close(dirty,1);check(discardId not in {d['id'] for d in closed['documents']} and {fixture}|others=={d['id'] for d in closed['documents']},'explicit discard closes exactly its document')
send('document',str(fixture));send('layer-name','Close-save fixture')
check(state()['documentId']==fixture and next(d for d in state()['documents'] if d['id']==fixture)['dirty'],'saved ASE fixture prepared for real save-and-close UI')
(args.output/'result.json').write_text(json.dumps({'passed':True,'fixture':fixture,'others':list(others)}),encoding='utf-8')
