"""YeGuo Pyxel AI client: stdlib only; call from PowerShell or any local agent."""
import argparse
import json
import os
from pathlib import Path
import time
import uuid

_root = Path(__file__).resolve().parent.parent
if _root.name == "Tools":
    _root = _root.parent / "bin/Release/net10.0"
DEFAULT_CONNECTION = _root / "UserData/Cache/PyxelAI/connection.json"


def request(operation, *, source=None, render_id=None, fresh=False, connection=DEFAULT_CONNECTION, timeout=35):
    info = json.loads(Path(connection).read_text(encoding="utf-8-sig"))
    if info["version"] != 1:
        raise RuntimeError("Unsupported YeGuo protocol")
    folder = Path(info["directory"])
    job = uuid.uuid4().hex
    data = {"version": 1, "operation": operation}
    if source is not None:
        data.update(source=source, fresh=fresh)
    if render_id is not None:
        data["renderId"] = render_id
    payload = json.dumps(data, ensure_ascii=False).encode("utf-8")
    if len(payload) > 262144:
        raise ValueError("Request exceeds 256 KiB")
    temporary = folder / (job + ".tmp")
    temporary.write_bytes(payload)
    temporary.rename(folder / (job + ".request.json"))
    response = folder / (job + ".response.json")
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        if response.exists():
            return json.loads(response.read_text(encoding="utf-8"))
        if not Path(connection).exists():
            raise RuntimeError("YeGuo AI interface was closed")
        time.sleep(0.1)
    raise TimeoutError(f"No reply for {job}. Inspect this request's response before retrying apply: {response}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("operation", choices=["state", "render", "apply"])
    parser.add_argument("--script", type=Path)
    parser.add_argument("--render-id")
    parser.add_argument("--fresh", action="store_true", help="Render for a new document; preserve the previous generated document")
    parser.add_argument("--connection", type=Path, default=DEFAULT_CONNECTION)
    args = parser.parse_args()
    if args.operation == "render" and not args.script:
        parser.error("render requires --script")
    if args.operation == "apply" and not args.render_id:
        parser.error("apply requires --render-id")
    try:
        result = request(args.operation, source=args.script.read_text(encoding="utf-8-sig") if args.script else None,
                         render_id=args.render_id, fresh=args.fresh, connection=args.connection)
        print(json.dumps(result, ensure_ascii=False))
        return 0 if result.get("ok") else 1
    except Exception as exc:
        print(json.dumps({"ok": False, "error": str(exc)}, ensure_ascii=False))
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
