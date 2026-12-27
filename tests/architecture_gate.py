"""Enforce current Rust core dependency directions without adding runtime layers."""
import os, json, re, subprocess
from pathlib import Path
env=os.environ.copy()
env.update(RUSTUP_HOME=r'F:\Rust\rustup', CARGO_HOME=r'F:\Rust\cargo', CARGO_TARGET_DIR=r'F:\Rust\YeGuoRustBuild\target-ui')
cargo=Path(env['CARGO_HOME'])/'bin'/'cargo.exe'
root=Path(__file__).resolve().parents[1]
metadata=json.loads(subprocess.check_output([str(cargo),'metadata','--no-deps','--offline','--format-version','1'],cwd=root,env=env))
core={'yeguo-plugin-core':set(),'yeguo-studio-color':set(),'yeguo-resource-core':set(),'yeguo-update-core':set(),'yeguo-light-viewport':set(),'yeguo-resource-manifest-core':set(),'yeguo-storage-core':set(),'yeguo-diy-core':set(),'yeguo-import-core':set(),'yeguo-editor-core':set(),'yeguo-resource-index-core':{'yeguo-resource-manifest-core','yeguo-resource-update-core'},'yeguo-diy-atlas':set(),'yeguo-resource-update-core':{'yeguo-resource-core','yeguo-resource-manifest-core'},'yeguo-light-core':set(),'yeguo-appearance':set(),'yeguo-text':set(),'yeguo-studio-core':set(),'yeguo-catalog':{'yeguo-text'},'yeguo-wardrobe':{'yeguo-appearance','yeguo-text'}}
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
host=root/'apps/yeguo-p/src-tauri/src'
routes=(host/'plugins.rs').read_text('utf8')
entry=(host/'lib.rs').read_text('utf8')
if entry.count('.invoke_handler(')!=1 or '.invoke_handler(plugins::dispatch)' not in entry:
 errors.append('all IPC must pass through plugins::dispatch')
commands=[]
for file in host.rglob('*.rs'):
 commands.extend(re.findall(r'#\[tauri::command[^\]]*\]\s*(?:pub\s+)?(?:async\s+)?fn\s+(\w+)',file.read_text('utf8')))
table=routes.split('modules! {',1)[1].split('impl Host',1)[0]
fixed=routes.split('tauri::generate_handler![',2)[-1].split(']',1)[0]
# Local maintenance remains available when network synchronisation is compiled out.
for name in commands:
 count=len(re.findall(r'\b'+name+r'\b',table+fixed))
 if count != (2 if name in ('get_resource_summary','clear_temp_cache') else 1):
  errors.append(f'{name}: unexpected registration count {count}')
for cap in re.findall(r'"(preview\.\w+)"',table):
 if f'.check("{cap}")' not in (host/'protocol.rs').read_text('utf8'):
  errors.append(f'missing protocol guard {cap}')
if '.check("light_embed_open")' not in (host/'light_embed.rs').read_text('utf8'):
 errors.append('missing bridge guard')
# Check canonical rule owners and the call sites used by the desktop adapter.
owners = {'resolve_equipped':'p-catalog', 'apply_constraints':'p-catalog',
          'runtime_code':'diy-core', 'load_favorites':'p-catalog', 'save_favorites':'p-catalog'}
for folder in [root/'crates', host]:
 for file in folder.rglob('*.rs'):
  if folder != host and 'src' not in file.parts: continue
  for name in re.findall(r'\bfn\s+(\w+)',file.read_text('utf8')):
   if name in owners and file != root/'crates'/owners[name]/'src/lib.rs':
    errors.append(f'duplicate domain rule {name}: {file}')
for file, calls in [(root/'crates/p-app/src/lib.rs', ['catalog::wear(', 'catalog::apply_constraints(', 'yeguo_catalog::apply(']),
                    (host/'dto.rs',['yeguo_p_catalog::resolve_equipped(']),
                    (host/'worker.rs',['related::recommend(', 'yeguo_appearance::parse('])]:
 for call in calls:
  if call not in file.read_text('utf8'): errors.append(f'{file}: missing delegation to {call}')
if len(set(commands))!=len(commands): errors.append('duplicate IPC command name')
assert not errors,'\n'.join(errors)
print(json.dumps({'commands':len(commands),'core_crates':len(core),'format_crates':len(formats),'forbidden_edges':0,'forbidden_platform_calls_detected':0,'scope':'static guard, not proof of semantic completeness'}))

