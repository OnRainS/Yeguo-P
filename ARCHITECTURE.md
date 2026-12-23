# YeGuo Rust — Headless modular-monolith architecture

Status: independent migration workspace; headless functional migration and isolated acceptance complete; native production host acceptance deferred. The released C# application and its existing working tree remain immutable. UI design/implementation and publication are explicitly deferred.

## Architectural direction

One process for P where practical, one process for Light where the existing launch and compatibility contract requires it. Crates are compile/test and ownership boundaries, not separate microservices. Separate platform adapters may launch the existing browser/editor runtime; do not duplicate their engines. User interfaces own layout, presentation, input and dialogs, not business rules.

```text
UI hosts (replaceable; not implemented)
        |
P application composition / Light application composition
        |
Domain services and explicit input/output ports
        |
Pure rule and format crates
        ^
Storage, files, OS, network, browser, native editor and renderer adapters
```

Dependencies point toward domain decisions and stable contracts. Domain code has no file, network, process or platform time operations. External resources, clock, ID generation, culture-dependent comparison, filesystem paths, editor acknowledgments and network transport are explicit adapters. No simulated private game bridge may be promoted as an actual implementation.

## Ownership map

| Area | Authority and interfaces | Adapter / acceptance boundary |
|---|---|---|
| Appearance & wardrobe | appearance; wardrobe; catalog; text comparison; Light session/ledger | wardrobe-json, Light files/dress flow; P catalog + assets + PApp; native/real account interactions stay at ports |
| Resources and updates | resource-core, manifest/index/update/import cores and typed snapshots | storage-fs, manifest/index JSON, pack, update IO, import/transfer/update host; version/index, ensure/archive and bulk orchestration via explicit transport |
| DIY / publishing | diy-core, diy-atlas and asset/metadata identities | diy-files, h5-package, import-bridge, diy-h5-bridge, DIY management/scanner and PApp refresh; one scanner and one transaction owner |
| Studio / drawing | studio-core, studio-format, color policy, hair rig and editor-core | studio-files, editor-fs, native protocol, document use cases, studio custom publish, rig workflow and AI palette/session adapters; actual editor is replaceable |
| Raster and formats | shared raster decoder plus explicitly named output semantics; ASE/SWF and H5 codec contracts | Pica export, P actor, catalog-face, Light preview and asset host; Skia GetPixel fixed24 vs SKImage.Encode skcms float32 are intentionally distinct API semantics, not interchangeable approximations |
| Light | light-core, light-viewport, explicit session and public bridge contracts | paths, files, preview/cache/browser ports, Flash configuration/Win32/PE version adapter. Real game/private DLL not reimplemented or falsely simulated. Headless runner exercises public boundary and returns unavailable when real bridge absent. |
| Startup / persistence | storage-core, update-core and explicit app bootstrap use cases | OS path migration, data-root selection, atomic persistence, crash-log rotation, runtime environment; actual installer/release only with separate authorization |

## Rules enforced

- Keep the original frozen C# source and actual oracle input/output separate from candidates. Compare values, pixel bytes, files and sequencing; distinguish intentional safety/bug fixes from behavioral parity.
- UI should call the headless application and stable ports. GUI entry points can be replaced without recompiling domain rules.
- A callback or trait is introduced only for a real platform or test boundary, not as a wrapper for every method. Related adapters may consolidate only if dependency direction and contracts remain explicit; crate count alone is not a success metric.
- For every change: workspace Cargo test and Clippy with all features, architecture gate, targeted frozen original differential fixtures; artifact paths must be temporary on F: and never be committed. Protect original files and published package hashes.
- Use NVIDIA Nanolize on equivalent functionality, not code deletion. Measure source/config tokens with the official tokenizer, record test code separately, measure dependencies and build times; do not compare incomplete non-UI Rust to full original GUI C# and call it a reduction.
- No automatic publication. Real browser/Flash, private game bridge and native editor GUI remain separate cross-host validation tasks. Five-server routes and behavior are preserved at the contracts, real user accounts are not touched.

See STATUS.md and contracts/parallel_receipts for dated actual results. contracts/LIGHT_NON_UI_CLOSURE.md records exact Light host boundaries. This document describes intended direction and current proven ownership; it does not certify unfinished or GUI functionality.
