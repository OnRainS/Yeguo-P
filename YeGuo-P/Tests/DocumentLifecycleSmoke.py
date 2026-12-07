"""Exercise the real host's asynchronous close requests in a disposable clean session.
This closes every document in the selected session and ends that test engine.
"""
import argparse
import json
from pathlib import Path
import time
import uuid
import psutil

parser=argparse.ArgumentParser()
parser.add_argument('--session',type=Path,required=True)
parser.add_argument('--pid',type=int,required=True)
parser.add_argument('--output',type=Path,required=True)
args=parser.parse_args()
args.output.mkdir(parents=True,exist_ok=True)
process=psutil.Process(args.pid)
assert Path(process.environ()['YEGUO_SESSION_DIR']).resolve()==args.session.resolve()
executable = Path(process.exe()).resolve()
project_root = Path(__file__).resolve().parents[1]
assert executable.name.casefold() == 'libresprite.exe', executable
assert project_root in executable.parents, executable

def state():return json.loads((args.session/'interface.json').read_text(encoding='utf-8'))
def send(action,arg='',error=False):
    request=uuid.uuid4().hex;tmp=args.session/'lifecycle-smoke.tmp'
    tmp.write_text(request+'\n'+action+'\n'+arg+'\n',encoding='utf-8');tmp.replace(args.session/'request.txt')
    until=time.monotonic()+5
    while time.monotonic()<until:
        time.sleep(.05)
        data=(args.session/'state.txt').read_text(encoding='utf-8').splitlines()
        if len(data)>=5 and data[3]==request:
            assert bool(data[4])==error,(action,data[4]);return state()
    raise TimeoutError(action)
def check(condition,label):assert condition,label;print('PASS:',label,flush=True)
def until(predicate):
    for _ in range(100):
        time.sleep(.1)
        if predicate():return
    raise TimeoutError('host did not finish close')
def nodes(items):
    for item in items:
        yield item
        yield from nodes(item.get('children',[]))
def command(name):
    token=next(n['token'] for n in nodes(state()['menu']) if n.get('id')==name and n.get('default'))
    return send('menu',str(token))

initial=state();assert initial['documents'] and all(not d['dirty'] for d in initial['documents'])
ids={d['id'] for d in initial['documents']}
send('shutdown-empty',error=True)
check(process.is_running() and {d['id'] for d in state()['documents']}==ids,'shutdown refuses a session containing documents')
new=send('new-document','8 8 0 0');identifier=new['documentId']
started=time.monotonic();command('CloseFile')
until(lambda:identifier not in {d['id'] for d in state()['documents']})
check({d['id'] for d in state()['documents']}==ids,'native CloseFile returns to host and closes only its clean tab')
check(not (args.session/'alert-request.txt').exists(),'CloseFile never enters the synchronous native alert')
closed_ms=round((time.monotonic()-started)*1000)
new=send('new-document','8 8 0 0');send('layer-name','Lifecycle save fixture')
send('save-document-as',str(args.output/'lifecycle-fixture.ase').encode().hex())
check((args.output/'lifecycle-fixture.ase').is_file(),'saved fixture remains available after session shutdown')
assert all(not d['dirty'] for d in state()['documents'])
command('CloseAllFiles')
def terminated():
    try:return not process.is_running() or process.status()==psutil.STATUS_ZOMBIE
    except psutil.NoSuchProcess:return True
until(terminated)
check(terminated(),'close-all closes remaining clean tabs and exits the empty engine')
check(not (args.session/'alert-request.txt').exists(),'empty shutdown bypasses the native Exit alert')
(args.output/'lifecycle-result.json').write_text(json.dumps({'passed':True,'single_close_ms':closed_ms,'fixture':str(args.output/'lifecycle-fixture.ase')},indent=2),encoding='utf-8')
