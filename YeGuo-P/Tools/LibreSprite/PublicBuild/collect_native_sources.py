"""Collect pinned native dependency sources and installed copyright notices.

The archives are the exact vcpkg downloads for the completed Release build,
not arbitrary latest versions. The result is a local review artifact.
"""
import argparse
import hashlib
import json
import pathlib
import shutil

ARCHIVES = {
    "brotli":"google-brotli-v1.2.0.tar.gz",
    "bzip2":"bzip2-1.0.8.tar.gz",
    "curl":"curl-curl-curl-8_23_0.tar.gz",
    "freetype":"freetype-freetype-VER-2-14-3.tar.gz",
    "giflib":"giflib-6.1.3.tar.gz",
    "libarchive":"libarchive-libarchive-v3.8.9.tar.gz",
    "libjpeg-turbo":"libjpeg-turbo-libjpeg-turbo-3.2.0.tar.gz",
    "liblzma":"tukaani-project-xz-v5.8.4.tar.gz",
    "libpng":"pnggroup-libpng-v1.6.59.tar.gz",
    "libspng":"randy408-libspng-v0.7.4.tar.gz",
    "lz4":"lz4-lz4-v1.10.0.tar.gz",
    "pixman":"pixman-pixman-pixman-0.46.4.tar.gz",
    "sdl2":"libsdl-org-SDL-release-2.32.10.tar.gz",
    "sdl2-image":"libsdl-org-SDL_image-release-2.8.12.tar.gz",
    "tinyxml2":"leethomason-tinyxml2-11.0.0.tar.gz",
    "zlib":"madler-zlib-v1.3.2.tar.gz",
    "zstd":"facebook-zstd-v1.5.7.tar.gz",
}

def main():
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--build",type=pathlib.Path,required=True)
    ap.add_argument("--ports",type=pathlib.Path,required=True)
    ap.add_argument("--output",type=pathlib.Path,required=True)
    a=ap.parse_args()
    if a.output.exists():
        raise SystemExit("Output already exists")
    shared=a.build/"installed-release"/"x64-windows-release"/"share"
    checked=[]
    for name,archive in ARCHIVES.items():
        path=a.build/"downloads"/archive
        digest=hashlib.sha512(path.read_bytes()).hexdigest()
        port=a.ports/name
        if digest not in (port/"portfile.cmake").read_text(encoding="utf-8").lower():
            raise SystemExit("Unverified source archive: "+name)
        license_path=shared/name/"copyright"
        if not license_path.is_file():
            raise SystemExit("Missing installed copyright: "+name)
        metadata=json.loads((port/"vcpkg.json").read_text(encoding="utf-8"))
        checked.append((path,license_path,{"port":name,"archive":archive,"sha512":digest,
                       "license_metadata":metadata.get("license"),
                       "copyright_sha256":hashlib.sha256(license_path.read_bytes()).hexdigest()}))
    out=a.output
    (out/"archives").mkdir(parents=True)
    (out/"notices").mkdir()
    for p,license,entry in checked:
        shutil.copyfile(p,out/"archives"/p.name)
        shutil.copyfile(license,out/"notices"/(entry["port"]+".txt"))
    (out/"manifest.json").write_text(json.dumps(
        {"status":"LOCAL_REVIEW","dependencies":[x[2] for x in checked],
         "notes":"libarchive BLAKE2 files offer CC0, selected instead of OpenSSL/Apache; see original notices. Port patches and modified LibreSprite are separately staged. Build tools not included."},
        indent=2)+"\n",encoding="utf-8")
    print("Verified source archives and notices:",len(checked))

if __name__=="__main__":
    main()
