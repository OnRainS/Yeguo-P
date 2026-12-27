# YeGuo P (Rust / Tauri 2)

Next-generation Rust + Tauri 2 rewrite of YeGuo P on the `rust-next` branch (legacy C# 0.2.3 / 0.3.0-rc.3 sources are archived on `feature/room-studio-ui`).

## Architecture
- `crates/`: Hexagonal pure-Rust core crates, format crates, and IO/platform adapters (`crates/plugin-core`, `crates/p-app`, `crates/appearance`, `crates/catalog`, `crates/wardrobe`, `crates/studio-*`, `crates/resource-*`, `crates/light-*`, etc.).
- `apps/yeguo-p/`: Tauri 2 + React desktop application, backend plugin wiring, and standalone/embedded `yeguo_cef84` Flash host.
- `contracts/`: Architecture and backend plugin contracts (`contracts/BACKEND_PLUGINS.md`).
- `tests/` & `tools/`: Static architecture gate (`tests/architecture_gate.py`), plugin matrix/replay/sandbox checks, and headless contract runners.

No production assets, account data, private Bridge binaries, Flash binaries, or release payloads are committed here.

## Build & Verification
Use the workspace Rust build cache (e.g. `CARGO_TARGET_DIR=F:\Rust\YeGuoRustBuild\target-ui`):

```powershell
python tests/architecture_gate.py
cargo check --workspace --offline
cargo test --workspace --offline
```
