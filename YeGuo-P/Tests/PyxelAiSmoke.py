"""Live AI contract test. Requires an enabled disposable YeGuo Pyxel workbench."""
import argparse
import importlib.util
import json
from pathlib import Path
import sys
import time
import uuid

root = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(root / "Tools/PyxelLab"))
from ai_client import request

parser = argparse.ArgumentParser()
parser.add_argument("--output", required=True, type=Path)
parser.add_argument("--session", type=Path)
args = parser.parse_args()
args.output.mkdir(parents=True, exist_ok=True)

def check(value, label):
    assert value, label
    print("PASS:", label, flush=True)

def state():
    result = request("state")
    assert result["ok"], result
    return result["state"]

source = (root / "Tools/PyxelLab/scene.py").read_text(encoding="utf-8-sig")
before = state()
render = request("render", source=source, fresh=True)
check(render["ok"] and render["Frames"] == 8 and Path(render["preview"]).is_file(), "AI render returns PNG contact sheet and animation metadata")
check(state() == before, "render leaves active document, dirty flag and undo history unchanged")
applied = request("apply", render_id=render["renderId"])
check(applied["ok"] and applied["applied"], "AI applies staged pixels to native workbench")
after = state()
check(after["documentId"] == applied["documentId"] and after["frames"] == 8 and after["sprite"]["width"] == 64, "native state exposes generated eight-frame document")
replay = request("apply", render_id=render["renderId"])
check(not replay["ok"] and state() == after, "duplicate apply cannot create another document")
failed = request("render", source="raise ValueError('AI test error')")
check(not failed["ok"] and "AI test error" in failed["error"] and state() == after, "script traceback returned without changing workbench")
rerender = request("render", source=source.replace("0x4D8FD6", "0xD64D8F"))
check(rerender["ok"], "worker recovers after script error")
updated = request("apply", render_id=rerender["renderId"])
check(updated["ok"] and updated["documentId"] == applied["documentId"] and updated["layerId"] == applied["layerId"], "AI iteration updates the same native document and layer")
(args.output / "result.json").write_text(json.dumps({"render": render, "applied": applied, "updated": updated}, ensure_ascii=False, indent=2), encoding="utf-8")

if args.session:
    def send(command, argument=""):
        job = uuid.uuid4().hex
        temp = args.session / "ai-smoke.tmp"
        temp.write_text(job + "\n" + command + "\n" + argument + "\n", encoding="utf-8")
        temp.replace(args.session / "request.txt")
        for _ in range(150):
            time.sleep(.1)
            reply = (args.session / "state.txt").read_text(encoding="utf-8").splitlines()
            if len(reply) >= 5 and reply[3] == job:
                assert not reply[4], reply
                return
        raise TimeoutError(command)
    staged = request("render", source=source)
    assert staged["ok"], staged
    send("layer-name", "AI conflict fixture")
    protected = state()
    conflict = request("apply", render_id=staged["renderId"])
    check(not conflict["ok"] and state() == protected, "editing after preview blocks stale AI apply without changing pixels/history")
    send("undo")
    send("save-document-as", str(args.output.resolve() / "ai-animation.ase").encode().hex())
    saved = state()
    timeout = request("render", source="while True: pass")
    check(not timeout["ok"] and state() == saved, "infinite loop times out without changing document")
    recovery = request("render", source=source, fresh=True)
    check(recovery["ok"], "worker restarts after timeout")
