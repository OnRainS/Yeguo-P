import pathlib,subprocess,os,random,json,hashlib,collections,itertools
r=pathlib.Path(r'G:\Documents\GitHub\YeGuo Rust');b=pathlib.Path(r'F:\Rust\YeGuoRewriteBaseline-20261224');build=pathlib.Path(r'F:\Rust\YeGuoRustBuild')
build.mkdir(exist_ok=True);(build/'tmp').mkdir(exist_ok=True)
os.environ.update(RUSTUP_HOME=r'F:\Rust\rustup',CARGO_HOME=r'F:\Rust\cargo',CARGO_TARGET_DIR=str(build/'target'),DOTNET_CLI_HOME=str(build/'dotnet-home'),NUGET_PACKAGES=str(build/'nuget'),DOTNET_CLI_TELEMETRY_OPTOUT='1',DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1',TEMP=str(build/'tmp'),TMP=str(build/'tmp'));os.environ['PATH']=r'F:\Rust\cargo\bin;'+os.environ['PATH']
def run(cmd,cwd,stdin=None):
 p=subprocess.run(cmd,cwd=cwd,input=stdin,capture_output=True,encoding='utf-8',errors='replace')
 if p.returncode:print(p.stdout,p.stderr,flush=True);raise RuntimeError(cmd)
 return p.stdout
def row(*v):return '|'.join(map(str,v))
def hx(s):return s.encode().hex()
extra=[]
orig=(b/'fixture-input.txt').read_text(encoding='utf-8')
extra += ['L'+v[1:] for v in orig.splitlines() if v.startswith('P|')]
rng=random.Random(240122)
for _ in range(40):
 ops=[]
 for i in range(130):
  op=rng.choice(['A','A','A','U','R'])
  ops.append('A,%s,%s,%s'%(rng.randint(-1,20),rng.choice([1,2,0]),rng.choice([1,2,22,23,100000])) if op=='A' else op)
 extra.append(row('H',';'.join(ops)))
extra.append(row('H',';'.join(['A,%s,2,1'%i for i in range(1,121)]+['U']*105+['R']*105)))
for v in itertools.product([1,3,5],[-1,0,1,3,5,7],[0,2,7],[0,1],[0,1],[0,1],[0,1,2],['-','1,4','3,7'],[0,1]):
 extra.append(row('T',*v))
for i in range(1000):
 extra.append(row('V',rng.randint(-5,100),rng.randint(-5,100),rng.randint(-2,110),rng.randint(-2,30)))
 extra.append(row('M',rng.randint(-5,100),rng.randint(-5,100),rng.randint(-200,200),rng.randint(-2,2),rng.randint(-2,100)))
 extra.append(row('D',rng.choice([-11,-5,-3.5,-2.5,-1.5,-.5,0,.5,1.5,2.5,3.5,5,11]),rng.choice([-2,0,.5,1,2,7])))
 extra.append(row('C',rng.randint(-1,10),rng.randint(-1,10),rng.randint(0,2),rng.choice(['-','0,0,4,5','3,2,8,7'])))
for i in range(1000):
 steps=';'.join(f'{rng.randint(-1,10)},{rng.randint(-100,8000)}' for j in range(rng.randrange(7))) or '-'
 extra.append(row('F',rng.choice([-2**63,-100000,-100,-1,0,1,100,100000,2**63-1]),steps))
 frames=','.join(map(str,[rng.randint(0,8) for j in range(rng.randrange(9))])) or '-'
 extra.append(row('Q',rng.choice(['','blink4','BLINK40','blink6','blink8','hat4','hat4s2','unknown']),frames,steps,rng.randint(0,1)))
 extra.append(row('N',rng.randint(-100,1000)))
for fav,only,part,search,sex,order in itertools.product(['-','1,2,5','10,22'],[0,1],['','hair','HAIR','coat',' '],['','al','  AL  ','1','blue','none'],range(4),range(4)):
 extra.append(row('K',fav,only,hx(part),hx(search),sex,order))
inputs='\n'.join(extra)+'\n'
ev=b/'extended';ev.mkdir(exist_ok=False)
(ev/'input.txt').write_text(inputs,encoding='utf-8')
print('freezing original',dict(collections.Counter(x.split('|')[0] for x in extra)),flush=True)
run(['dotnet','build','Oracle.csproj','-c','Release','--nologo'],b/'oracle')
expected=run(['dotnet',str(b/'oracle/bin/Release/net10.0/Oracle.dll')],b/'oracle',inputs)
assert len(expected.splitlines())==len(extra)
(ev/'original-output.txt').write_text(expected,encoding='utf-8')
print('ORACLE SHA',hashlib.sha256(expected.encode()).hexdigest(),flush=True)
run(['cargo','fmt','--all'],r)
run(['cargo','test','--workspace','--offline'],r)
run(['cargo','clippy','--workspace','--all-targets','--offline','--','-D','warnings'],r)
run(['cargo','build','--workspace','--release','--offline'],r)
exe=build/'target/release/yeguo-contract-runner.exe'
a=run([str(exe)],r,orig);p_oracle=(b/'cs_frozen_oracle.stdout.txt').read_text(encoding='utf-8')
assert a==p_oracle,'P old baseline mismatch'
actual=run([str(exe)],r,inputs)
dif=[{'line':i,'input':extra[i],'expected':x,'actual':y} for i,(x,y) in enumerate(zip(expected.splitlines(),actual.splitlines())) if x!=y]
counts=collections.Counter(v.split('|')[0] for v in extra); mismatch=collections.Counter(v['input'].split('|')[0] for v in dif)
results={'original_p_rows':len(a.splitlines()),'p_mismatch':0,'extra_rows':len(extra),'extra_actual_rows':len(actual.splitlines()),'cases':dict(counts),'mismatch':len(dif),'mismatch_by_case':dict(mismatch),'examples':dif[:15],'input_sha256':hashlib.sha256(inputs.encode()).hexdigest(),'expected_sha256':hashlib.sha256(expected.encode()).hexdigest(),'rust_sha256':hashlib.sha256(actual.encode()).hexdigest()}
out=build/'evidence';out.mkdir(exist_ok=True);(out/'r003-parity.json').write_text(json.dumps(results,ensure_ascii=False,indent=2),encoding='utf-8')
print(json.dumps(results,ensure_ascii=False,indent=2),flush=True)
assert not dif and len(actual.splitlines())==len(extra)
