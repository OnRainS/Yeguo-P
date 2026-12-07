# YeGuo P – public-source candidate

This is a source/build review, not an authorization to publish. The original
development history and locally cached assets are not part of this snapshot.

## Build on Windows x64

1. Install .NET 10 SDK, Python 3, and the tools described in
   `Tools/LibreSprite/PublicBuild/BUILDING.md`.
2. Build the accompanying modified LibreSprite source with the pinned overlay
   ports and both native targets. Run `sanitize_runtime.py` on its output.
3. Keep the accompanying LibreSprite source tree next to YeGuo-P; the managed build copies the canonical fonts into its runtime layout. Supply the resulting clean native directory to the managed application:

```powershell
$native = (Resolve-Path ./native-clean).Path
dotnet publish YeGuo.UI.Prototype.csproj -c Release -r win-x64 --self-contained true "-p:PublicNativeRuntime=$native" -p:PublicCandidate=true -p:PublishReadyToRun=true -p:DebugType=None -p:DebugSymbols=false -o ./build/public-candidate
```

Distribute the corresponding source and all applicable notices together with the
audited binaries. Do not bundle development logs, debug symbols, or user data.

## Runtime prerequisites

Windows x64. The .NET runtime is bundled. Install the latest supported Microsoft Visual C++ v14 x64 Redistributable if it is not already installed: https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist/.

## First use

The candidate excludes prebuilt clothing/catalog, furniture and other
unapproved game assets. It includes only the specifically reviewed character
base-model and directional reference assets and compact first-party templates
described in LICENSE-SCOPE.md and the accompanying SOURCES.md files. A new
installation shows the base character and an empty clothing catalog. The
resource center can check official resource availability; use only assets you
are authorized to use. Automatic resource download is on by default and can be disabled in Settings. Fresh installations never import older application data automatically. The
application keeps its own data under `UserData` by default.

User-provided reference files can be placed in
`UserData/Resources/Assets/` using the supported reference subdirectory layout.
Custom projects can be opened from the workbench. The included compact
templates support creating new clothing; face-decoration templates and
unapproved practice assets are excluded. Basic drawing and file editing do
not require any game-specific template.

The embedded drawing core is LibreSprite under its existing GPLv2 terms.
The YeGuo P program's license scope is described in LICENSE-SCOPE.md.
See the accompanying native and managed dependency notices.
