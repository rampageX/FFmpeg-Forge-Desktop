# Builds openmodeldb.json (embedded in FFmpegForge.exe) from a clone of github.com/OpenModelDB/open-model-database (GPL-3.0).
#   python build_catalog.py <clone> openmodeldb.json
import json, glob, os, re, sys
src, out = sys.argv[1:3]
SKIP = {"cain": "frame interpolation", "cain-yuv": "frame interpolation", "rife": "frame interpolation", "ludvae": "adds noise (training tool)"}
arch = json.load(open(src + "/data/architectures.json")); users = json.load(open(src + "/data/users.json")); L = []; no = []
for f in sorted(glob.glob(src + "/data/models/*.json"), key=str.lower):
    m = json.load(open(f, encoding="utf-8")); i = os.path.basename(f)[:-5]
    if m["architecture"] in SKIP: no.append([i, SKIP[m["architecture"]]]); continue
    a = m["author"] if isinstance(m["author"], list) else [m["author"]]
    d = re.sub(r"\[([^\]]*)\]\([^)]*\)", r"\1", m.get("description") or ""); d = re.sub(r"https?://\S+", "", d); d = re.sub(r"[*_`#>]+", "", d); d = re.sub(r"(?m)^\s*(Name|License|Author|Network|Scale|Release Date|Iterations|epoch|batch_size|HR_size|H_size|Dataset|Number of train images|OTF Training|Pretrained_Model_G|n_channels|Category|Github Release Link)\s*:?.*$", "", d); d = re.sub(r"\s+", " ", d).strip(); d = re.sub(r"^(Purpose|Description)\s*:\s*", "", d)
    q = re.split(r"\bDescription\s*:\s*", d)
    if len(q) > 1 and len(q[-1]) > 25: d = q[-1]
    d = re.sub(r"^Link to Github Release \S+\s*", "", d)
    if len(d) > 420: d = d[:417].rsplit(" ", 1)[0] + "…"
    res = [r for r in m["resources"] if r["platform"] in ("pytorch", "onnx")]
    L.append({"i": i, "n": m["name"].strip(), "a": ", ".join(users.get(x, {}).get("name", x) for x in a), "l": m.get("license") or "", "t": m["tags"], "d": d, "y": m["date"], "k": arch[m["architecture"]]["name"], "s": m["scale"], "c": m["inputChannels"],
              "f": [[r["type"], r["size"], r["sha256"], r["urls"]] for r in sorted(res, key=lambda r: (r["platform"] != "pytorch", "fp16" in r["urls"][0].lower()))]})
json.dump({"count": len(L), "skipped": no, "models": L}, open(out, "w", encoding="utf-8"), ensure_ascii=False, separators=(",", ":")); print(len(L), "models,", len(no), "left out", no)
