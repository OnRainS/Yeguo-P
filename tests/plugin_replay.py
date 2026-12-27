"""Read-only differential replay. Build yeguo-contract-runner --release first."""
from pathlib import Path
import subprocess

baseline = Path(r"F:\Rust\YeGuoRewriteBaseline-20261224")
runner = Path(r"F:\Rust\YeGuoRustBuild\target-ui\release\yeguo-contract-runner.exe")
for source, oracle in [("fixture-input.txt", "cs_frozen_oracle.stdout.txt"),
                       ("extended/input.txt", "extended/original-output.txt")]:
    expected = (baseline / oracle).read_text("utf8")
    result = subprocess.run([runner], input=(baseline / source).read_text("utf8"),
                            encoding="utf8", capture_output=True, check=True)
    if result.stdout != expected:
        raise SystemExit(f"contract mismatch: {source}")
    print(source, len(expected.splitlines()), "rows match")
