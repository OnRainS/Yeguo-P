"""Build the private Windows x64 candidate from this checkout.

Run python build.py. For a fresh native build use an x64 VS Developer
PowerShell with VCPKG_ROOT and pwsh on PATH.
"""
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import zipfile
import argparse
import re
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parent
APP = ROOT / "YeGuo-P"
NATIVE = ROOT / "LibreSprite"
TOOLS = APP / "Tools/LibreSprite/PublicBuild"
PORTS = NATIVE / "Tools/vcpkg-registry/microsoft-vcpkg-a2f9862/ports"
BUILD = ROOT / "Build"
RELEASE = ROOT / "Release"
VELOPACK_VERSION = "1.2.161"
LIGHT = APP / "Components/YeGuoLight"
LIGHT_PRIVATE_BRIDGE = Path(os.environ.get("YEGUO_LIGHT_BRIDGE", ROOT.parent / "YeGuo Light Private/src/YeGuo.Light.Bridge/bin/x64/Release/net462/YeGuo.Light.Bridge.dll"))
VPK = BUILD/"Tools/Velopack/vpk.exe"
VPK_VENDOR = BUILD/("Tools/Velopack/.store/vpk/"+VELOPACK_VERSION+"/vpk/"+VELOPACK_VERSION+"/vendor")
VPK_RELEASES = BUILD/"Velopack/Releases"

def sha(data):
    return hashlib.sha256(data).hexdigest()

def digest(path):
    return sha(path.read_bytes())

def run(*args, cwd=ROOT):
    print(">", Path(str(args[0])).name, flush=True)
    subprocess.run([str(a) for a in args], cwd=cwd, check=True)

def files(folder):
    return sorted(p for p in folder.rglob("*") if p.is_file())

def inputs():
    return [p for p in files(NATIVE) + files(TOOLS)
            if p.name != "BUILDING.md" and "__pycache__" not in p.parts]

def key():
    return sha("".join(f"{p.relative_to(ROOT).as_posix()} {digest(p)}\n"
                       for p in inputs()).encode())

def record(cache):
    data = {p.relative_to(cache).as_posix(): digest(p)
            for p in files(cache) if p.name != "hashes.json"}
    (cache/"hashes.json").write_text(json.dumps(data, indent=2), encoding="utf-8")

def valid(cache):
    try:
        data = json.loads((cache/"hashes.json").read_text(encoding="utf-8"))
        return (all((cache/"native"/n).is_file() for n in ("yeguo-editor-host.dll", "libresprite.exe"))
                and data == {p.relative_to(cache).as_posix(): digest(p)
                             for p in files(cache) if p.name != "hashes.json"})
    except (OSError, ValueError):
        return False

def seed(cache, runtime_zip, source_zip):
    # Only the previously verified R20 archives may initialize this cache.
    if digest(runtime_zip) != "114cd7cdb33a1ebccef1c66d63515916582e390c9bbff9a0b31440f9e95003aa".lower():
        raise RuntimeError("Unexpected R20 runtime archive")
    if digest(source_zip) != "687aee4ffe4917e2250ec5af0b68ef97e00b5d794c5d6c0f9b72f639c4a201f5":
        raise RuntimeError("Unexpected R20 source archive")
    with zipfile.ZipFile(source_zip) as z:
        old = {n.split("/",1)[1]: n for n in z.namelist() if "/" in n and not n.endswith("/")}
        current = {p.relative_to(ROOT).as_posix(): p for p in inputs()}
        prior = {n for n in old if (n.startswith("LibreSprite/") or
                 n.startswith("YeGuo-P/Tools/LibreSprite/PublicBuild/")) and not n.endswith("/BUILDING.md")}
        if prior != set(current):
            raise RuntimeError("Native source file list changed; rebuild required")
        normalized = 0
        for name,p in current.items():
            a,b = p.read_bytes(), z.read(old[name])
            if a != b:
                if b"\0" in a or b"\0" in b or a.replace(b"\r\n",b"\n") != b.replace(b"\r\n",b"\n"):
                    raise RuntimeError("Native input changed: "+name)
                normalized += 1
        print("Verified native inputs:", len(current), "line-ending-only differences:", normalized, flush=True)
    (cache/"native").mkdir(parents=True)
    with zipfile.ZipFile(runtime_zip) as z:
        for n in z.namelist():
            rel = n.split("/",1)[-1]
            if n.endswith("/"):
                continue
            if rel.startswith("ThirdParty/LibreSprite/InProcessDeps/") and rel.endswith(".dll"):
                dest = cache/"native"/Path(rel).name
            elif rel == "ThirdParty/LibreSprite/libresprite.exe":
                dest = cache/"native/libresprite.exe"
            elif rel.startswith("ThirdParty/Notices/"):
                dest = cache/rel.removeprefix("ThirdParty/")
            else:
                continue
            dest.parent.mkdir(parents=True, exist_ok=True)
            dest.write_bytes(z.read(n))
    record(cache)

def rebuild(cache):
    vcpkg = os.environ.get("VCPKG_ROOT")
    if not vcpkg:
        raise RuntimeError("Fresh native build: open x64 VS Developer PowerShell and set VCPKG_ROOT")
    native_build = BUILD/"native-build"
    run("pwsh", "-NoProfile", "-File", TOOLS/"configure.ps1",
        "-NativeSource", NATIVE, "-RegistryPorts", PORTS, "-VcpkgRoot", vcpkg,
        "-BuildDirectory", native_build)
    cache.mkdir(parents=True)
    run(sys.executable, TOOLS/"sanitize_runtime.py", native_build/"cmake-release/bin", cache/"native")
    companion = cache/"companion"
    run(sys.executable, TOOLS/"collect_native_sources.py", "--build", native_build,
        "--ports", PORTS, "--output", companion)
    shutil.copytree(companion/"notices", cache/"Notices/Native")
    shutil.copy2(companion/"manifest.json", cache/"Notices/Native/manifest.json")
    record(cache)

def graph(stage):
    deps = json.loads((stage/"YeGuo.P.deps.json").read_text(encoding="utf-8"))
    return {k.removeprefix("runtimepack.") for k,v in deps["targets"][deps["runtimeTarget"]["name"]].items()
            if (v.get("runtime") or v.get("native")) and not k.startswith(("YeGuo.P/","SukiUI/"))}

def managed_notices(cache, stage):
    dest = stage/"ThirdParty/Notices/Managed"
    cached = cache/"Notices/Managed"
    if cached.is_dir():
        m = json.loads((cached/"manifest.json").read_text(encoding="utf-8"))
        if not m.get("missing_notices") and graph(stage) == {f"{r['id']}/{r['version']}" for r in m["packages"]}:
            for r in m["packages"]:
                for n in r["notices"]:
                    if digest(cached/(r["id"]+"-"+r["version"])/n["path"]) != n["sha256"]:
                        raise RuntimeError("Managed notice hash mismatch")
            shutil.copytree(cached, dest)
            return
    run(sys.executable, TOOLS/"collect_managed_notices.py", "--assets", APP/"obj/project.assets.json",
        "--stage", stage, "--output", dest)
    m = json.loads((dest/"manifest.json").read_text(encoding="utf-8"))
    if m.get("missing_notices"):
        raise RuntimeError("Missing managed notices; review required")

def stage_optional_flash(light_stage):
    override = os.environ.get("YEGUO_LIGHT_FLASH_RUNTIME", "")
    if override:
        flash_file = Path(override)
    else:
        # CefFlash runtime used by the verified local YeGuo Light build. Formal releases
        # must remain playable without a developer-only environment variable.
        candidates = [
            BUILD/"Debug/Components/YeGuoLight/Assets/Plugins/pepflashplayer.dll",
            RELEASE/"Current/YeGuoP-win-x64-Direct/Components/YeGuoLight/Assets/Plugins/pepflashplayer.dll",
        ]
        flash_file = next((x for x in candidates if x.is_file()), None)
        if flash_file is None:
            raise RuntimeError("CefFlash runtime missing; formal package must include pepflashplayer.dll")
    if not flash_file.is_file():
        raise RuntimeError("YEGUO_LIGHT_FLASH_RUNTIME does not point to a file")
    target = light_stage/"Assets/Plugins/pepflashplayer.dll"
    target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(flash_file, target)
    print("NOTICE: Local Flash runtime included; see THIRD_PARTY_NOTICES.md for source and unverified terms.", flush=True)
    return True


def wrap_setup(out, work):
    # The inner installer remains Velopack's unmodified, version-matched binary.
    setup = out/"YeGuoP-win-x64-Setup.exe"
    wrapper = work/"YeGuoSetup.exe"
    compiler = Path(os.environ["WINDIR"])/"Microsoft.NET/Framework64/v4.0.30319/csc.exe"
    run(compiler, "/nologo", "/target:winexe", "/platform:x64", "/codepage:65001",
        "/optimize+", "/r:System.Windows.Forms.dll", "/r:System.Drawing.dll",
        f"/win32icon:{APP/'Assets/Branding/YeGuo.ico'}", f"/out:{wrapper}",
        f"/resource:{setup},payload", ROOT/"WindowsSetup.cs")
    wrapper.replace(setup)

def verify_layout(folder, installed=False):
    manifest = folder/"ThirdParty/Notices/YeGuo-P/SHA256SUMS.txt"
    if not manifest.is_file():
        manifest = folder/"SHA256SUMS.txt"
    if not manifest.is_file():
        raise RuntimeError("Missing release checksum manifest")
    expected = {}
    for line in manifest.read_text(encoding="utf-8-sig").splitlines():
        value, rel = line.split("  ", 1)
        expected[rel] = value.lower()
    found = set()
    for base, dirs, names in os.walk(folder):
        base = Path(base)
        if installed and base == folder:
            dirs[:] = [d for d in dirs if d != "UserData"]
        for name in names:
            p = base/name
            rel = p.relative_to(folder).as_posix()
            if p == manifest or (installed and rel == "UserData.location.json"):
                continue
            if rel not in expected or digest(p) != expected[rel]:
                raise RuntimeError("Modified or unknown release file; refusing replacement: "+rel)
            found.add(rel)
    if found != set(expected):
        raise RuntimeError("Missing files in release; refusing replacement")

def ensure_closed():
    listing = subprocess.run(["tasklist", "/FI", "IMAGENAME eq YeGuo.P.exe", "/FO", "CSV", "/NH"],
                             capture_output=True, check=True).stdout.lower()
    if b'"yeguo.p.exe"' in listing:
        raise RuntimeError("Close YeGuo P before installing the prepared release")

def install_prepared():
    name = "YeGuo-P-win-x64"
    ready = BUILD/"Ready"
    stage, archive = ready/name, ready/(name+".zip")
    final, finalzip = RELEASE/name, RELEASE/(name+".zip")
    ensure_closed()
    if not (stage.is_dir() and archive.is_file()):
        raise RuntimeError("Expected prepared release directory/ZIP pair")
    fresh = not final.exists() and not finalzip.exists()
    if not fresh and not (final.is_dir() and finalzip.is_file()):
        raise RuntimeError("Incomplete existing release directory/ZIP pair; refusing replacement")
    verify_layout(stage)
    if not fresh:
        verify_layout(final, installed=True)
    with zipfile.ZipFile(archive) as z:
        actual = {n for n in z.namelist() if not n.endswith("/")}
        expected = {name+"/"+p.relative_to(stage).as_posix() for p in files(stage)}
        if actual != expected:
            raise RuntimeError("Prepared archive contents mismatch")
        for p in files(stage):
            if sha(z.read(name+"/"+p.relative_to(stage).as_posix())) != digest(p):
                raise RuntimeError("Prepared archive hash mismatch")
    ensure_closed()
    if fresh:
        # A user may have deliberately removed the previous installation.
        # The prepared payload has already passed layout and ZIP hash checks.
        stage.rename(final)
        try:
            archive.rename(finalzip)
        except BaseException:
            final.rename(stage)
            raise
        ready.rmdir()
        print("Installed single-file release (fresh installation)", flush=True)
        print("INSTALL_COMPLETE", flush=True)
        return
    backup = Path(tempfile.mkdtemp(prefix="release-rollback-", dir=BUILD))
    old, oldzip = backup/name, backup/(name+".zip")
    carried = []
    try:
        final.rename(old)
        finalzip.rename(oldzip)
        stage.rename(final)
        archive.rename(finalzip)
        for leaf in ("UserData", "UserData.location.json"):
            src = old/leaf
            if src.exists() or src.is_symlink():
                if (final/leaf).exists():
                    raise RuntimeError("Unexpected user data in prepared release")
                src.rename(final/leaf)
                carried.append(leaf)
        print("Installed single-file release; preserved:", carried, flush=True)
    except BaseException:
        for leaf in reversed(carried):
            (final/leaf).rename(old/leaf)
        if old.exists():
            if final.exists():
                final.rename(stage)
            old.rename(final)
        if oldzip.exists():
            if finalzip.exists():
                finalzip.rename(archive)
            oldzip.rename(finalzip)
        raise
    # The old immutable files were verified before replacement; no user data remains here.
    shutil.rmtree(backup)
    ready.rmdir()
    print("INSTALL_COMPLETE", flush=True)


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--seed-runtime", type=Path)
    ap.add_argument("--seed-source", type=Path)
    ap.add_argument("--velopack", action="store_true", help="Build portable and full/delta Velopack release assets")
    ap.add_argument("--prepare", action="store_true", help="Build into Build/Ready without touching the installed release")
    ap.add_argument("--install-prepared", action="store_true", help="Replace a closed installation, preserving user data")
    ap.add_argument("--public", action="store_true", help="Public distribution remains blocked; report the gate")
    ap.add_argument("--internal-rc", metavar="VERSION", help="Build a labeled private Velopack prerelease, e.g. 0.2.2-rc.1")
    ap.add_argument("--output", type=Path, help="New output directory for --internal-rc (must not exist)")
    ap.add_argument("--cached-native-only", action="store_true", help="Require a hash-verified native cache; never rebuild it")
    a = ap.parse_args()
    if a.public:
        ap.error("PUBLIC DISTRIBUTION BLOCKED: see YeGuo-P/THIRD_PARTY_NOTICES.md. Resolve editor license compatibility, corresponding-source completeness and the remaining independent release checks before distribution. Internal builds are not clearance.")
    if a.output is not None and not a.internal_rc:
        ap.error("--output requires --internal-rc")
    if a.internal_rc:
        if a.prepare or a.install_prepared or not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+-rc\.[1-9][0-9]*", a.internal_rc):
            ap.error("--internal-rc requires a version like 0.2.2-rc.1 and cannot install/prepare an existing release")
        a.velopack = True
    if a.velopack and (a.install_prepared or a.prepare):
        ap.error("Velopack has a separate staging and install workflow")
    if a.install_prepared:
        install_prepared()
        return
    if bool(a.seed_runtime) != bool(a.seed_source):
        ap.error("Supply both seed archives or neither")
    base_version = ET.parse(APP/"YeGuo.UI.Prototype.csproj").findtext("PropertyGroup/Version")
    version = a.internal_rc or base_version
    if a.internal_rc and tuple(map(int, version.split("-")[0].split("."))) <= tuple(map(int, base_version.split("-")[0].split("."))):
        ap.error("Internal prerelease must be newer than the current stable version")
    if a.internal_rc:
        destination = (a.output or BUILD/"Temp"/version).resolve()
        if destination.exists():
            ap.error("Internal RC output already exists; use a fresh directory")
    BUILD.mkdir(exist_ok=True)
    if not a.internal_rc:
        RELEASE.mkdir(exist_ok=True)
    cache = BUILD/"NativeCache"/key()
    if not valid(cache):
        if a.cached_native_only:
            raise RuntimeError("No valid native cache for this exact source snapshot")
        if cache.exists():
            raise RuntimeError("Invalid/partial native cache; inspect or remove it before retrying")
        if a.seed_runtime:
            seed(cache, a.seed_runtime, a.seed_source)
        else:
            rebuild(cache)
    if not valid(cache):
        raise RuntimeError("Native cache verification failed")
    print("Native cache verified:", len(list((cache/"native").iterdir())), "files", flush=True)
    name = "YeGuo-P-win-x64"
    if a.velopack:
        if not VPK.is_file():
            raise RuntimeError(f"Install pinned vpk: dotnet tool install vpk --tool-path {VPK.parent} --version {VELOPACK_VERSION}")
        if not a.internal_rc:
            destination = VPK_RELEASES
    else:
        if version and tuple(map(int, version.split("."))) >= (0,2,0):
            raise RuntimeError("Use --velopack for v0.2.0 and later")
        destination = BUILD/"Ready" if a.prepare else RELEASE
    if not a.internal_rc:
        destination.mkdir(parents=True, exist_ok=True)
    final = destination/name
    finalzip = destination/(name+".zip")
    if final.exists() or finalzip.exists():
        raise RuntimeError("Release already exists: move the previous version before rebuilding")
    generated = [d for base in (APP, APP/"ThirdParty/SukiUI") for d in (base/"bin",base/"obj") if not d.exists()]
    try:
        (BUILD/"Temp").mkdir(exist_ok=True)
        with tempfile.TemporaryDirectory(prefix="publish-", dir=BUILD/"Temp") as tmp:
            stage = Path(tmp)/name
            run("dotnet","publish", APP/"YeGuo.UI.Prototype.csproj","-c","Release","-r","win-x64",
                "--self-contained","true", "-p:PublicCandidate=true", f"-p:Version={version}",
                f"-p:PublicNativeRuntime={cache/'native'}","-p:PublishReadyToRun=true",
                "-p:DebugType=None","-p:DebugSymbols=false",
                "-p:PublishSingleFile=true","-p:IncludeNativeLibrariesForSelfExtract=false",
                "-p:IncludeAllContentForSelfExtract=false","-p:PublishTrimmed=false","-o",stage)
            # Build and stage YeGuo Light as a separately isolated component. Its protocol source is never in this repository.
            light_project = LIGHT/"YeGuo.Light.Desktop/YeGuo.Light.Desktop.csproj"
            light_build = LIGHT/"YeGuo.Light.Desktop/bin/x64/Release/net462"
            if not LIGHT_PRIVATE_BRIDGE.is_file():
                raise RuntimeError("Missing private YeGuo Light Bridge DLL; set YEGUO_LIGHT_BRIDGE to the audited binary")
            run("dotnet","build",light_project,"-c","Release","-p:Platform=x64")
            light_stage = stage/"Components/YeGuoLight"
            light_stage.mkdir(parents=True, exist_ok=True)
            # YeGuo legacy layout: CEF is owned by Light under Assets/CefSharp.
            cef_names = {"cef.pak", "cef_100_percent.pak", "cef_200_percent.pak", "cef_extensions.pak", "chrome_elf.dll", "d3dcompiler_47.dll", "devtools_resources.pak", "icudtl.dat", "libcef.dll", "libEGL.dll", "libGLESv2.dll", "snapshot_blob.bin", "v8_context_snapshot.bin"}
            for p in files(light_build):
                rel = p.relative_to(light_build)
                rel_posix = rel.as_posix().lower()
                # A prior publish can leave a second entire Light/CEF distribution here.
                if rel_posix.startswith("win-x64/"):
                    continue
                # The Flash host only uses English and Simplified Chinese UI locales.
                if rel_posix.startswith("locales/") and p.name.lower() not in ("en-us.pak", "zh-cn.pak"):
                    continue
                # DevTools UI is not exposed by the game-only Flash host.
                if p.name.lower() == "devtools_resources.pak":
                    continue
                if "assets/preview" in rel_posix or p.suffix.lower() in (".pdb", ".xml") or p.name == "README.txt":
                    continue
                if rel_posix.startswith(("runtime/flash/", "assets/plugins/")) or p.name.lower() in ("pepflashplayer.dll", "cefsharp.browsersubprocess.exe", "cefsharp.browsersubprocess.core.dll"):
                    continue  # copy optional Flash only from the explicit local input
                if rel_posix.startswith(("locales/", "swiftshader/")):
                    dest = light_stage/"Assets/CefSharp"/rel
                elif len(rel.parts) == 1 and (p.name.startswith("CefSharp.") or p.name in cef_names):
                    dest = light_stage/"Assets/CefSharp"/p.name
                else:
                    dest = light_stage/rel
                dest.parent.mkdir(parents=True, exist_ok=True)
                shutil.copy2(p,dest)
            # Two visible entry points; Light runtime stays isolated under Components.
            light_binary = light_stage/"YeGuo.Light.Desktop.exe"
            if not light_binary.is_file():
                raise RuntimeError("YeGuo Light desktop executable missing from component stage")
            shutil.move(str(light_binary), str(stage/"YeGuo.Light.exe"))
            light_config = light_stage/"YeGuo.Light.Desktop.exe.config"
            if light_config.is_file():
                shutil.move(str(light_config), str(stage/"YeGuo.Light.exe.config"))
            # Legacy Flash launches ComSpec; ship our tiny no-op WinExe to suppress transient black consoles.
            helper_project = LIGHT/"YeGuo.Light.EmptyExe/YeGuo.Light.EmptyExe.csproj"
            run("dotnet", "build", helper_project, "-c", "Release")
            helper_binary = LIGHT/"YeGuo.Light.EmptyExe/bin/Release/net462/Yeguo.EmptyExe.exe"
            helper_dest = light_stage/"Assets/Helpers/Yeguo.EmptyExe.exe"
            helper_dest.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(helper_binary, helper_dest)
            # Light outfit previews require the canonical actor base layers.
            # Stage them explicitly because Light runs from Components/YeGuoLight
            # while the source assets are owned by the main application.
            actor_base_src = APP / "Assets/ActorBase"
            actor_base_dst = light_stage / "Assets/ActorBase"
            required_actor_base = (
                "model_fbody.png", "model_fleg.png", "model_fhead.png",
                "model_mbody.png", "model_mleg.png", "model_mhead.png",
            )
            actor_base_dst.mkdir(parents=True, exist_ok=True)
            for name in required_actor_base:
                source = actor_base_src / name
                if not source.is_file():
                    raise RuntimeError("Missing required Light actor base asset: " + str(source))
                shutil.copy2(source, actor_base_dst / name)
            flash_included = stage_optional_flash(light_stage)
            # Ensure no CEF runtime DLL spills into the YeGuo P root.
            cef = [p.relative_to(stage).as_posix() for p in files(stage) if p.name.lower() == "libcef.dll"]
            if cef != ["Components/YeGuoLight/Assets/CefSharp/libcef.dll"] or (light_stage/"win-x64").exists():
                raise RuntimeError("Expected one canonical Light CEF runtime, no nested publish tree")
            shutil.copy2(LIGHT_PRIVATE_BRIDGE, light_stage/"YeGuo.Light.Bridge.dll")
            # Fail before packaging if managed Light assemblies are stale or entry points are duplicated.
            run(sys.executable, APP/"Tests/LightAssemblyStagingSmoke.py", "--stage", stage, "--configuration", "Release")
            # Game-owned preview assets and Flash runtime are deliberately not sourced from the public repository.
            for n in ("LICENSE","LICENSE-SCOPE.md","README-PUBLIC.md","THIRD_PARTY_NOTICES.md"):
                documents = stage/"ThirdParty/Notices/YeGuo-P"
                documents.mkdir(parents=True, exist_ok=True)
                shutil.copy2(APP/n, documents/n)
            shutil.copytree(cache/"Notices/Native", stage/"ThirdParty/Notices/Native")
            shutil.copytree(LIGHT/"ThirdPartyNotices", stage/"ThirdParty/Notices/YeGuo-Light")
            if a.internal_rc:
                evidence = ROOT/"internal-rc-source.json"
                (documents/"INTERNAL-ONLY.txt").write_text(
                    f"YeGuo P {version}: private internal validation only. Do not publish.\n"
                    + ("The optional local Flash runtime is included. See THIRD_PARTY_NOTICES.md for provenance and license caveats.\n"
                       if flash_included else "The optional Flash runtime is not included.\n")
                    + "See THIRD_PARTY_NOTICES.md for the independent public distribution gates.\n",
                    encoding="utf-8")
                if evidence.is_file():
                    shutil.copy2(evidence, documents/"internal-rc-source.json")
            # The dependency graph is bundled into the executable; use the build copy for notice collection.
            deps = APP/"bin/Compile/Release/net10.0/win-x64/YeGuo.P.deps.json"
            shutil.copy2(deps, stage/"YeGuo.P.deps.json")
            managed_notices(cache, stage)
            (stage/"YeGuo.P.deps.json").unlink()
            # Required studio references are shipped locally, never fetched from old installations.
            for rel in ("Assets/ActionPoseReference/actor8_atlas.png",
                        "Assets/ActionPoseReference/clothes-rig-v1.json",
                        *(f"Assets/ActorDirections/dir{d}_{part}.png"
                          for d in (3, 7) for part in ("leg", "body", "head", "arm"))):
                if not (stage/rel).is_file() or digest(stage/rel) != digest(APP/rel):
                    raise RuntimeError("Missing or inconsistent studio reference: "+rel)
            # Base expression resources are an explicit owner-confirmed allowlist.
            for folder, suffixes in (("FaceLooks", ("m", "f")),
                                     ("FaceLooksDirectional", ("dir3", "dir5")),
                                     ("FacePreviews", ("m", "f")),
                                     ("FaceIconPreviews", ("m", "f"))):
                for face in range(1, 23):
                    for suffix in suffixes:
                        rel = f"Assets/{folder}/{face:03}_{suffix}.png"
                        if not (stage/rel).is_file() or digest(stage/rel) != digest(APP/rel):
                            raise RuntimeError("Missing expression asset: "+rel)
            rel = "data/facelook_names.json"
            if not (stage/rel).is_file() or digest(stage/rel) != digest(APP/rel):
                raise RuntimeError("Missing expression names")
            for p in (cache/"native").glob("*.dll"):
                if digest(p) != digest(stage/"ThirdParty/LibreSprite/InProcessDeps"/p.name):
                    raise RuntimeError("Native DLL mismatch")
            for p in (NATIVE/"data/fonts").glob("*.ttf"):
                if digest(p) != digest(stage/"ThirdParty/LibreSprite/data/fonts"/p.name):
                    raise RuntimeError("Font mismatch")
            for p in files(stage):
                if p.suffix.lower() == ".pdb":
                    p.unlink()  # NuGet native packages may include their own symbols.
                    continue
                if p.suffix.lower() == ".log" or "userdata" in str(p.relative_to(stage)).lower():
                    raise RuntimeError("Unexpected private or debug artifact: "+p.name)
            if (stage/"createdump.exe").exists():
                (stage/"createdump.exe").unlink()
            # Keep native libraries beside the executable; .NET otherwise extracts
            # them into the system profile before managed Main can set TEMP.
            native_files = {"av_libglesv2.dll", "libHarfBuzzSharp.dll", "libSkiaSharp.dll"}
            if {p.name for p in stage.glob("*.dll")} != native_files or (stage/"YeGuo.P.exe").stat().st_size < 10*1024*1024:
                raise RuntimeError("Single-file layout validation failed")
            if not (stage/"YeGuo.P.exe").is_file() or not (stage/"YeGuo.Light.exe").is_file():
                raise RuntimeError("Missing executable")
            if a.velopack:
                native_notice = VPK_VENDOR/"THIRD_PARTY_NOTICES.md"
                if not native_notice.is_file():
                    raise RuntimeError("Missing Velopack native third-party notices")
                target = stage/"ThirdParty/Notices/Velopack"
                target.mkdir(parents=True, exist_ok=True)
                shutil.copy2(native_notice, target/native_notice.name)
            (stage/"ThirdParty/Notices/YeGuo-P/SHA256SUMS.txt").write_text("".join(
                f"{digest(p)}  {p.relative_to(stage).as_posix()}\n" for p in files(stage)),encoding="utf-8")
            if a.velopack:
                verify_layout(stage)
                # Pack an internal candidate to a disposable folder, then promote the complete set.
                # A failed build must not leave a misleading partially published-looking archive.
                out = Path(tmp)/"release" if a.internal_rc else destination
                out.mkdir(parents=True, exist_ok=True)
                run(VPK,"pack","-u","YeGuoP","-v",version,"-p",stage,
                    "-e","YeGuo.P.exe","-r","win-x64","-c","win-x64",
                    "--packTitle","YeGuo P","--icon", APP/"Assets/Branding/YeGuo.ico",
                    "--shortcuts","StartMenuRoot","-o",out)
                wrap_setup(out, Path(tmp))
                # Velopack also creates a redundant Portable.zip. Keep only Setup.exe,
                # Direct.zip and the update feed; Direct.zip is the extract-and-run edition.
                redundant = out / "YeGuoP-win-x64-Portable.zip"
                if redundant.exists():
                    redundant.unlink()
                # User-facing flat portable ZIP: extract directly to the application root.
                # It already stages the two real entry points (YeGuo.P.exe / YeGuo.Light.exe);
                # no proxy/outer launcher is permitted.
                portable = out/"YeGuoP-win-x64-Direct.zip"
                with zipfile.ZipFile(portable, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as z:
                    for entry in files(stage):
                        z.write(entry, entry.relative_to(stage).as_posix())
                with zipfile.ZipFile(portable) as z:
                    for entry in files(stage):
                        rel = entry.relative_to(stage).as_posix()
                        if sha(z.read(rel)) != digest(entry):
                            raise RuntimeError("Direct portable archive verification failed: " + rel)
                manifest = out/"assets.win-x64.json"
                assets = json.loads(manifest.read_text(encoding="utf-8-sig"))
                for asset in assets:
                    if asset.get("RelativeFileName") == redundant.name:
                        asset["RelativeFileName"] = portable.name
                manifest.write_text(json.dumps(assets, separators=(",", ":")), encoding="utf-8")
                if a.internal_rc:
                    destination.parent.mkdir(parents=True, exist_ok=True)
                    out.rename(destination)
                for p in sorted(destination.iterdir()):
                    if p.is_file():
                        print("VELOPACK_ASSET",p.name,p.stat().st_size,digest(p),flush=True)
                print("VELOPACK_BUILD_COMPLETE",version,flush=True)
                return
            archive = Path(tmp)/(name+".zip")
            with zipfile.ZipFile(archive,"w",zipfile.ZIP_DEFLATED,compresslevel=6) as z:
                for p in files(stage):
                    z.write(p, name+"/"+p.relative_to(stage).as_posix())
            with zipfile.ZipFile(archive) as z:
                for p in files(stage):
                    if sha(z.read(name+"/"+p.relative_to(stage).as_posix())) != digest(p):
                        raise RuntimeError("Archive verification failed")
            shutil.move(str(stage),str(final))
            shutil.move(str(archive),str(finalzip))
            print("BUILD_COMPLETE", finalzip.name, finalzip.stat().st_size, digest(finalzip), flush=True)
    finally:
        for d in generated:
            if d.exists():
                shutil.rmtree(d)

if __name__ == "__main__":
    main()
