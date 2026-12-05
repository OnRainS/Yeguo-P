"""Collect copyright notices for the actual published Windows runtime graph."""
import argparse
import hashlib
import json
import pathlib
import re
import shutil
import urllib.request
import urllib.error
import xml.etree.ElementTree as ET

def root_notices(folder):
    return [x for x in sorted(folder.iterdir()) if x.is_file() and
            re.search(r"license|notice|copying",x.name,re.I)]

def metadata(folder):
    spec=next(folder.glob("*.nuspec"))
    m=next(x for x in ET.parse(spec).getroot() if x.tag.endswith("metadata"))
    f={x.tag.split("}")[-1]:x for x in m}
    lic=f.get("license")
    repo=f.get("repository")
    return (lic.text if lic is not None else None,
            dict(repo.attrib) if repo is not None else {})

def download_lic(repo, cache):
    match=re.fullmatch(r"https://github\.com/([^/]+/[^/]+?)(?:\.git)?/?",repo.get("url",""))
    commit=repo.get("commit","")
    if not match or not re.fullmatch(r"[0-9a-f]{40}",commit):
        raise RuntimeError("Missing pinned upstream repository")
    stem=f"https://raw.githubusercontent.com/{match.group(1)}/{commit}/"
    if stem in cache:
        return cache[stem]
    for name in ("licence.md","COPYING","LICENSE","LICENSE.md","LICENSE.txt","LICENCE","LICENCE.md"):
        url=stem+name
        try:
            request=urllib.request.Request(url,headers={"User-Agent":"YeGuo-P-source-review"})
            with urllib.request.urlopen(request,timeout=20) as response:
                data=response.read(1024*1024)
            if b"copyright" in data.lower() and b"permission" in data.lower():
                result=[(name,data,url)]
                for extra in ("NOTICE.md","NOTICE.txt","NOTICE"):
                    try:
                        u=stem+extra
                        with urllib.request.urlopen(urllib.request.Request(u,headers={"User-Agent":"YeGuo-P-source-review"}),timeout=15) as r:
                            result.append((extra,r.read(1024*1024),u))
                        break
                    except (urllib.error.URLError,TimeoutError):
                        continue
                cache[stem]=result
                return result
        except (urllib.error.URLError, TimeoutError):
            continue
    raise RuntimeError("No pinned license located")

def main():
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--assets",type=pathlib.Path,required=True)
    ap.add_argument("--stage",type=pathlib.Path,required=True)
    ap.add_argument("--output",type=pathlib.Path,required=True)
    a=ap.parse_args()
    if a.output.exists():
        raise SystemExit("Output exists")
    assets=json.loads(a.assets.read_text(encoding="utf-8-sig"))
    deps=json.loads((a.stage/"YeGuo.P.deps.json").read_text(encoding="utf-8-sig"))
    graph=deps["targets"][deps["runtimeTarget"]["name"]]
    folders=[pathlib.Path(x) for x in assets["packageFolders"]]
    cache={}
    report=[]
    a.output.mkdir(parents=True)
    for key,v in sorted(graph.items()):
        if not (v.get("runtime") or v.get("native")):
            continue
        if key.startswith(("YeGuo.P/","SukiUI/")):
            continue
        package,version=key.split("/",1)
        if package.startswith("runtimepack."):
            package=package[len("runtimepack."):]
            path=package.lower()+"/"+version
        elif key in assets["libraries"] and assets["libraries"][key]["type"]=="package":
            path=assets["libraries"][key]["path"]
        else:
            raise RuntimeError("Unknown published dependency: "+key)
        folder=next(p/path for p in folders if (p/path).is_dir())
        license,repo=metadata(folder)
        out=a.output/(package+"-"+version)
        out.mkdir()
        row={"id":package,"version":version,"license":license,"repository":repo,
             "notices":[]}
        for p in root_notices(folder):
            data=p.read_bytes()
            shutil.copyfile(p,out/p.name)
            row["notices"].append({"path":p.name,"sha256":hashlib.sha256(data).hexdigest(),"origin":"NuGet package"})
        if not row["notices"]:
            try:
                for name,data,url in download_lic(repo,cache):
                    (out/name).write_bytes(data)
                    row["notices"].append({"path":name,"sha256":hashlib.sha256(data).hexdigest(),"origin":url})
            except Exception as e:
                row["review_required"]=str(e)
        report.append(row)
        print(package,version,"notices",len(row["notices"]),flush=True)
    pending=[r["id"] for r in report if not r["notices"]]
    (a.output/"manifest.json").write_text(json.dumps(
        {"status":"LOCAL_REVIEW","packages":report,"missing_notices":pending,
         "limitations":"License notices are necessary but do not certify all transitive embedded components. Review Avalonia Inter font and native Skia/ANGLE/HarfBuzz notices separately."},
        indent=2)+"\n",encoding="utf-8")
    print("Packages",len(report),"missing",pending)

if __name__=="__main__":
    main()
