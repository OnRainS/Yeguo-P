"""Fail closed if a YeGuo Light package mixes different assembly builds."""
from __future__ import annotations
import argparse
import hashlib
from pathlib import Path
import sys
import zipfile

ROOT = Path(__file__).resolve().parents[2]
LIGHT = ROOT / "YeGuo-P/Components/YeGuoLight/YeGuo.Light.Desktop"
DEPS = ("YeGuo.Light.Core.dll", "YeGuo.Light.Protocol.Abstractions.dll", "Newtonsoft.Json.dll", "SimpleMvvm.dll")

def sha(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()

def audit(get, expected, label):
    problems = []
    for name in DEPS:
        try:
            packaged = get("Components/YeGuoLight/" + name)
            built = (expected / name).read_bytes()
            if sha(packaged) != sha(built):
                problems.append(f"{name}: packaged version differs from matching build output")
        except (KeyError, FileNotFoundError) as exc:
            problems.append(f"{name}: missing ({exc})")
    for target, source in (
        ("YeGuo.Light.exe", "YeGuo.Light.Desktop.exe"),
        ("YeGuo.Light.exe.config", "YeGuo.Light.Desktop.exe.config"),
    ):
        try:
            if sha(get(target)) != sha((expected / source).read_bytes()):
                problems.append(f"{target}: entry point differs from matching build output")
        except (KeyError, FileNotFoundError) as exc:
            problems.append(f"{target}: missing ({exc})")
    for name in ("YeGuo.P.exe",):
        try: get(name)
        except (KeyError, FileNotFoundError): problems.append(f"missing {name}")
    for stale in ("Components/YeGuoLight/YeGuo.Light.Desktop.exe", "Components/YeGuoLight/YeGuo.Light.exe"):
        try: get(stale)
        except (KeyError, FileNotFoundError): pass
        else: problems.append(f"obsolete extra entry point: {stale}")
    print(label + ": " + ("PASS" if not problems else "FAIL"))
    for p in problems: print("  " + p)
    return not problems

def main():
    p = argparse.ArgumentParser()
    p.add_argument("--debug", action="store_true")
    p.add_argument("--stage", type=Path)
    p.add_argument("--configuration", choices=("Debug", "Release"))
    p.add_argument("--zip", dest="zipfile", type=Path)
    args = p.parse_args()
    if args.stage:
        if not args.configuration:
            p.error("--stage requires --configuration")
        stage = args.stage
        expected = LIGHT / f"bin/x64/{args.configuration}/net462"
        ok = audit(lambda name: (stage / name).read_bytes(), expected, str(stage))
    elif args.debug:
        stage = ROOT / "Build/Debug"
        expected = LIGHT / "bin/x64/Debug/net462"
        ok = audit(lambda name: (stage / name).read_bytes(), expected, "Debug")
    elif args.zipfile:
        expected = LIGHT / "bin/x64/Release/net462"
        with zipfile.ZipFile(args.zipfile) as z:
            ok = audit(z.read, expected, str(args.zipfile))
    else:
        p.error("provide --debug or --zip")
    return 0 if ok else 1

if __name__ == "__main__":
    sys.exit(main())
