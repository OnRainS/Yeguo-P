from pathlib import Path
import os,subprocess,json,hashlib
p=Path(r'F:\Rust\YeGuoRustBuild\evidence\culture-nls-probe');e=Path(r'F:\Rust\YeGuoRustBuild\evidence\culture-icu-rust');e.mkdir(exist_ok=False)
env=os.environ.copy();env.update(RUSTUP_HOME=r'F:\Rust\rustup',CARGO_HOME=r'F:\Rust\cargo',CARGO_TARGET_DIR=r'F:\Rust\YeGuoRustBuild\target',TEMP=r'F:\Rust\YeGuoRustBuild\tmp',TMP=r'F:\Rust\YeGuoRustBuild\tmp')
cargo=str(Path(env['CARGO_HOME'])/'bin/cargo.exe');subprocess.run([cargo,'build','--offline','-p','yeguo-text-icu','--example','icu_contract'],env=env,check=True)
data=(p/'input.jsonl').read_text(encoding='utf-8');expected=(p/'expected.jsonl').read_text(encoding='utf-8')
a=subprocess.run([str(Path(env['CARGO_TARGET_DIR'])/'debug/examples/icu_contract.exe')],env=env,input=data,encoding='utf-8',capture_output=True,check=True)
x=[json.loads(s)for s in expected.splitlines()];y=[json.loads(s)for s in a.stdout.splitlines()];(e/'actual.jsonl').write_text(a.stdout,encoding='utf-8')
assert len(x)==len(y)
diff=[i for i,(u,v) in enumerate(zip(x,y))if u!=v]
assert not diff,diff[:10]
result={'rows':len(x),'mismatch':0,'cultures':['zh-CN','en-US','tr-TR','ja-JP'],'expected_sha256':hashlib.sha256((p/'expected.jsonl').read_bytes()).hexdigest()}
(e/'result.json').write_text(json.dumps(result,indent=2));print(result)

