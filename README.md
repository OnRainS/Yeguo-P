# YeGuo P

Private R20 source-review snapshot. This repository starts with a clean history.

## Local Windows x64 build

Double-click Build.cmd (with a verified native cache), or from this repository root run:

    python build.py

Requires Python 3.10+ and .NET 10 SDK. An existing verified native cache is
reused automatically. If the cache is missing or native build inputs change,
run from an x64 Visual Studio Developer PowerShell with pwsh, CMake, Ninja
and VCPKG_ROOT configured as described in
[the native build instructions](YeGuo-P/Tools/LibreSprite/PublicBuild/BUILDING.md).

The script reads this repository only, writes native build/cache data to
../Build, and writes the executable directory and ZIP to ../Release.
For an existing installation, close YeGuo P and use python build.py --prepare
then python build.py --install-prepared. The installer verifies the old
and new payloads and preserves UserData and UserData.location.json.
The runtime uses a single bundled EXE; external resources remain beside it.
No old development repository is required after cache initialization.
To initialize the cache from the verified R20 archive pair, pass
--seed-runtime and --seed-source with their respective archive paths.
This optional migration step refuses changed native source contents.

See [build instructions](YeGuo-P/README-PUBLIC.md) and the accompanying
license scope. This candidate is not cleared for public distribution;
do not publish pending review.
