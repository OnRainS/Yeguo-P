# Rebuilding the embedded LibreSprite host

This document describes the candidate Windows x64 Release build procedure for
the YeGuo P in-process editor host. It does not describe the full upstream
LibreSprite desktop application.

## Required tools

- Windows 10/11 x64.
- Visual Studio 2026 with the Desktop development with C++ workload and a
  Windows SDK.
- Visual Studio x64 Developer PowerShell.
- CMake and Ninja available on PATH (the Visual Studio workload provides them).
- PowerShell Core 7.6.3 or later (pwsh.exe) available on PATH.
- The vcpkg installation shipped with Visual Studio, or a compatible vcpkg
  installation containing scripts/buildsystems/vcpkg.cmake.

The build script deliberately isolates TEMP, TMP, APPDATA, LOCALAPPDATA,
HOME, USERPROFILE, and Git's global configuration under the build directory.
This avoids inheriting machine-specific paths and user Git configuration.

## Source layout

Extract the source archive so that these two folders are available:

- YeGuo-P/Tools/LibreSprite/PublicBuild
- LibreSprite/ (the corresponding modified LibreSprite source tree)

The LibreSprite/Tools/vcpkg-registry/microsoft-vcpkg-a2f9862/ports directory
contains the selected, versioned overlay ports needed by the manifest. Do not
replace them with arbitrary current ports.

## Build

Open an x64 Visual Studio Developer PowerShell and run:

~~~powershell
$projectRoot = (Resolve-Path ".\YeGuo-P").Path
$nativeRoot = (Resolve-Path ".\LibreSprite").Path
$vcpkgRoot = $env:VCPKG_ROOT
$registryPorts = Join-Path $nativeRoot "Tools\vcpkg-registry\microsoft-vcpkg-a2f9862\ports"
$build = Join-Path $projectRoot "artifacts\libresprite-public-release"
& (Join-Path $projectRoot "Tools\LibreSprite\PublicBuild\configure.ps1") -NativeSource $nativeRoot -VcpkgRoot $vcpkgRoot -RegistryPorts $registryPorts -BuildDirectory $build
~~~

Set VCPKG_ROOT to your vcpkg installation directory before running the command. R20 was rebuilt from a fresh source extraction in a separate build directory on the same Windows host, using pinned third-party download and binary caches. A cold-cache rebuild on a separate clean Windows installation remains outstanding.

The build uses the x64-windows-release overlay triplet. Only Release dynamic
libraries are built. WebP support and optional PkgConfig discovery are disabled
for this Windows host build. libarchive's crypto feature is disabled; curl uses
Windows SSPI/Schannel rather than OpenSSL. Pixman is built without its optional pthreads backend on MSVC.

The build script first installs the manifest dependencies, then configures
CMake and builds the yeguo-editor-host and libresprite targets. It does not copy files into an
installed YeGuo P directory and does not replace an existing runtime.

## Output and verification

The resulting host DLL and batch diagnostic executable are produced under the CMake build output directory.
The exact output location is printed by CMake after a successful build.

Before packaging, inspect the host and every transitive DLL dependency with
dumpbin /dependents. The release must not contain OpenSSL DLLs or any
development-machine paths. Package only the Release DLLs required by the host,
the corresponding upstream data resources (not user files), and all applicable license
notices.

The vcpkg manifest, selected overlay ports, port patches, and upstream source
archives are part of the corresponding source materials. Keep the generated
build directory, package caches, and downloaded tool binaries out of the
source archive.

## Distribution candidate

The independent native build now completes for both targets. Prepare a new
private-path-free copy with:

~~~powershell
python Tools/LibreSprite/PublicBuild/sanitize_runtime.py ./native-build/cmake-release/bin ./native-clean
~~~

The input build is preserved. CodeView references are reduced to file names;
the three SDL2 assertion-source diagnostic strings are similarly shortened.
Unsigned binaries only; checksums are updated if necessary. Verify imports,
exports, runtime loading and the release privacy scan before packaging.

The matching source archives and copyright files can be collected with
collect_native_sources.py against the same vcpkg build directory and pinned
overlay ports.
