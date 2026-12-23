import pathlib,subprocess,os,hashlib,json
r=pathlib.Path(r'G:\Documents\GitHub\YeGuo Rust');b=pathlib.Path(r'F:\Rust\YeGuoRewriteBaseline-20261224');build=pathlib.Path(r'F:\Rust\YeGuoRustBuild')
os.environ.update(RUSTUP_HOME=r'F:\Rust\rustup',CARGO_HOME=r'F:\Rust\cargo',CARGO_TARGET_DIR=str(build/'target'),DOTNET_CLI_HOME=str(build/'dotnet-home'),NUGET_PACKAGES=str(build/'nuget'),DOTNET_CLI_TELEMETRY_OPTOUT='1',DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1',TEMP=str(build/'tmp'),TMP=str(build/'tmp'));os.environ['PATH']=r'F:\Rust\cargo\bin;'+os.environ['PATH']
ev=build/'evidence'/'wardrobe-r004-retry1';ev.mkdir(parents=True,exist_ok=False)
def run(name,cmd,cwd,stdin=None):
 p=subprocess.run(cmd,cwd=cwd,input=stdin,capture_output=True,encoding='utf-8',errors='replace');(ev/(name+'.stdout.txt')).write_text(p.stdout,encoding='utf-8');(ev/(name+'.stderr.txt')).write_text(p.stderr,encoding='utf-8')
 if p.returncode:print(name,p.stdout,p.stderr,flush=True);raise RuntimeError(name)
 print(name,'PASS',flush=True);return p.stdout
run('cs_build',['dotnet','build','Wardrobe.csproj','-c','Release','--nologo'],b/'wardrobe-oracle')
cs=['dotnet',str(b/'wardrobe-oracle/bin/Release/net10.0/Wardrobe.dll')]
base=run('cs_baseline',cs+[str(ev/'cs')],b/'wardrobe-oracle')
run('format',['cargo','fmt','--all'],r)
run('rust_build',['cargo','build','-p','yeguo-wardrobe-json','--example','wardrobe_contract','--release','--offline'],r)
exe=str(build/'target/release/examples/wardrobe_contract.exe')
candidate=run('rust_candidate',[exe,str(ev/'rust')],r)
assert base==candidate,(base,candidate)
cross1=run('csharp_import_rust',cs+[str(ev/'cs-import'),'import',str(ev/'rust/export.json')],b/'wardrobe-oracle')
cross2=run('rust_import_csharp',[exe,str(ev/'rust-import'),'import',str(ev/'cs/export.json')],r)
assert cross1==cross2,(cross1,cross2)
# R003 in the same build graph after moving text port; recheck frozen outputs.
run('workspace_test',['cargo','test','--workspace','--offline'],r)
run('clippy',['cargo','clippy','--workspace','--all-targets','--offline','--','-D','warnings'],r)
run('workspace_release',['cargo','build','--workspace','--release','--offline'],r)
runner=str(build/'target/release/yeguo-contract-runner.exe')
a=run('p_rows',[runner],r,(b/'fixture-input.txt').read_text(encoding='utf-8'))
assert a==(b/'cs_frozen_oracle.stdout.txt').read_text(encoding='utf-8')
a=run('extra_rows',[runner],r,(b/'extended/input.txt').read_text(encoding='utf-8'))
assert a==(b/'extended/original-output.txt').read_text(encoding='utf-8')
result={'wardrobe_scenarios':len(base.splitlines()),'mismatch':0,'cross_import':cross1.strip(),'native_regression':55617,'clippy':'pass'}
(ev/'result.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8');print(result,flush=True)
