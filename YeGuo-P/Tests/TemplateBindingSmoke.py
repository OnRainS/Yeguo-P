"""Read-only document/selection binding checks; use a disposable classified template session."""
import argparse
import json
from pathlib import Path
import time
import uuid

parser = argparse.ArgumentParser()
parser.add_argument('--session', required=True, type=Path)
parser.add_argument('--output', required=True, type=Path)
args = parser.parse_args()
session = args.session
args.output.mkdir(parents=True, exist_ok=True)

def state(): return json.loads((session / 'interface.json').read_text(encoding='utf-8'))
def send(action, argument='', error=False):
    job = uuid.uuid4().hex
    temporary = session / 'binding-smoke.tmp'
    temporary.write_text(job + '\n' + action + '\n' + argument + '\n', encoding='utf-8')
    temporary.replace(session / 'request.txt')
    for _ in range(100):
        time.sleep(.1)
        reply = (session / 'state.txt').read_text(encoding='utf-8').splitlines()
        if len(reply) >= 5 and reply[3] == job:
            assert bool(reply[4]) == error, (action, reply[4])
            return state()
    raise TimeoutError(action)

def check(condition, message):
    assert condition, message
    print('PASS:', message, flush=True)

initial = state()
project = initial['project']
meta = json.loads(Path(project).with_suffix('.yeguo.json').read_text(encoding='utf-8'))
assert meta['importMode'] == 'classified-atlas-v1' and initial['sessionProject']
layers = [x['name'] for x in meta['layers'] if x['export']]
identifier, generation = initial['documentId'], initial['editGeneration']

def bind(names, document=identifier, version=generation, error=False):
    job = uuid.uuid4().hex
    config = session / ('binding-' + job + '.txt')
    config.write_text(project + '\n' + '\n'.join(names) + '\n', encoding='utf-8')
    try:
        return send('bind-template', f'{document} {version} {job}', error)
    finally:
        config.unlink(missing_ok=True)

def invariant(current):
    return current['documentId'] == identifier and current['editGeneration'] == generation and current['undoHistory'] == initial['undoHistory'] and current['documents'] == initial['documents']

check(invariant(bind(layers, version=0, error=True)), 'stale binding rejected without document/history changes')
check(invariant(bind(layers, document=identifier + 100000, error=True)), 'wrong document rejected')
check(invariant(bind(['missing-layer'], error=True)), 'missing layer rejected before replacing current bindings')
reference = next(x['index'] for x in initial['layers'] if x['binding'] < 0)
send('layer-index', str(reference))
current = bind(layers)
check(invariant(current), 'valid binding does not edit pixels or undo history')
check([x['name'] for x in current['layers'] if x['binding'] >= 0] == layers, 'all template paint layers have stable bindings')
check(next(x for x in current['layers'] if x['active'])['binding'] >= 0, 'reference selection moves to paint layer for immediate drawing')
(args.output / 'binding-smoke-result.json').write_text(json.dumps({'passed': True, 'document': identifier, 'layers': layers}, ensure_ascii=False, indent=2), encoding='utf-8')
