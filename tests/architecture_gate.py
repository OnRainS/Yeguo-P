"""Enforce current Rust core dependency directions without adding runtime layers."""
import os, json, re, subprocess
from pathlib import Path
env=os.environ.copy()
env.update(RUSTUP_HOME=r'F:\Rust\rustup', CARGO_HOME=r'F:\Rust\cargo', CARGO_TARGET_DIR=r'F:\Rust\YeGuoRustBuild\target')
cargo=Path(env['CARGO_HOME'])/'bin'/'cargo.exe'
root=Path(__file__).resolve().parents[1]
metadata=json.loads(subprocess.check_output([str(cargo),'metadata','--no-deps','--offline','--format-version','1'],cwd=root,env=env))
core={'yeguo-studio-color':set(),'yeguo-resource-core':set(),'yeguo-update-core':set(),'yeguo-light-viewport':set(),'yeguo-resource-manifest-core':set(),'yeguo-storage-core':set(),'yeguo-diy-core':set(),'yeguo-import-core':set(),'yeguo-editor-core':set(),'yeguo-resource-index-core':{'yeguo-resource-manifest-core','yeguo-resource-update-core'},'yeguo-diy-atlas':set(),'yeguo-resource-update-core':{'yeguo-resource-core','yeguo-resource-manifest-core'},'yeguo-light-core':set(),'yeguo-appearance':set(),'yeguo-text':set(),'yeguo-studio-core':set(),'yeguo-catalog':{'yeguo-text'},'yeguo-wardrobe':{'yeguo-appearance','yeguo-text'}}
pkgs={p['name']:p for p in metadata['packages']}
formats={"yeguo-hair-rig-core":{"flate2","serde","serde_json"},"yeguo-studio-format":{"flate2","serde_json"},"yeguo-pica-export-plan":{"serde_json"},"yeguo-light-swf":{"flate2","serde_json"},"yeguo-light-swf-tables":{"serde_json"}}
assert set(core)|set(formats)<=set(pkgs)
errors=[]
for name,allowed in (core|formats).items():
 p=pkgs[name]
 for dep in p['dependencies']:
  if dep.get('kind')=='dev':continue
  if dep['name'] not in allowed or (name in core and not dep.get('path')):
   errors.append(f'{name} forbidden dependency {dep["name"]}')
 for file in (Path(p['manifest_path']).parent/'src').rglob('*.rs'):
  code=file.read_text(encoding='utf-8-sig')
  # Intentionally conservative source guard, supplemented by code review and dependency metadata.
  forbidden=r'\bstd::(?:fs|net|process|env)\b|\b(?:SystemTime|Instant)\s*::\s*now|\bstd::\{[^}]*\b(?:fs|net|process|env)\b'
  if re.search(forbidden,code):errors.append(f'{name}: forbidden platform call/import in {file.name}')
assert not errors,'\n'.join(errors)
print(json.dumps({'core_crates':len(core),'format_crates':len(formats),'forbidden_edges':0,'forbidden_platform_calls_detected':0,'scope':'static guard, not proof of semantic completeness'}))

