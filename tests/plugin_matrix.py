"""Check the standalone desktop host, which has its own Cargo workspace."""
from pathlib import Path
import os
import subprocess

root = Path(__file__).resolve().parents[1]
host = root / "apps/yeguo-p/src-tauri"
env = dict(os.environ, CARGO_TARGET_DIR=r"F:\Rust\YeGuoRustBuild\target-ui")

def cargo(cwd, *args):
    subprocess.run(["cargo", *args, "--offline", "--locked"], cwd=cwd, env=env, check=True)

cargo(root, "test", "-p", "yeguo-plugin-core")
for features in [[], ["studio"], ["game"], ["sync"], ["themes"], ["game", "studio", "sync", "themes"]]:
    print("Host features", features, flush=True)
    opts = ["--no-default-features", "--features", ",".join(features)]
    cargo(host, "check", "--lib", *opts)
    cargo(host, "test", "--lib", *opts)
    subprocess.run(["cargo", "clippy", "--lib", "--tests", "--offline", "--locked",
                    *opts, "--", "-D", "warnings"], cwd=host, env=env, check=True)
