# FFmpeg Forge 4.3 - downloads model files from a Hugging Face repository for install_explorer_vision.bat
# (Python standard library only). The repository's current commit is resolved once and every file is taken from that
# commit; each file is checked against the hash Hugging Face publishes for it (SHA-256 for LFS files, the git blob SHA-1
# otherwise) and kept only when it matches. What was downloaded is written to source.txt in the destination folder.
#   python forge_xm_fetch.py -repo OWNER/NAME -path FOLDER -pattern GLOB [-pattern GLOB ...] -dest DIR [-prefer A,B ...] [-one]
#   -one: keep only one file: the first -prefer group whose words are all in its path, else the first match
import argparse, fnmatch, hashlib, json, os, sys, time, urllib.parse, urllib.request

UA = {"User-Agent": "FFmpegForge/4.3 (model installer)"}


def say(msg):
    sys.stdout.write(msg + "\n"); sys.stdout.flush()


def get_json(url):
    req = urllib.request.Request(url, headers=UA)
    with urllib.request.urlopen(req, timeout=60) as r:
        data = r.read().decode("utf-8")
        link = r.headers.get("Link") or ""
    nxt = None
    for part in link.split(","):
        if 'rel="next"' in part and "<" in part:
            nxt = part[part.index("<") + 1:part.index(">")]
    return json.loads(data), nxt


def tree(repo, commit, path):
    url = "https://huggingface.co/api/models/%s/tree/%s/%s?recursive=true&expand=false" % (
        repo, commit, urllib.parse.quote(path.strip("/")))
    out = []
    while url:
        items, url = get_json(url)
        out += [i for i in items if i.get("type") == "file"]
    return out


def digest(path, lfs):
    h = hashlib.sha256() if lfs else hashlib.sha1()
    if not lfs:
        h.update(b"blob %d\0" % os.path.getsize(path))
    with open(path, "rb") as f:
        for b in iter(lambda: f.read(1 << 22), b""):
            h.update(b)
    return h.hexdigest()


def fetch(repo, commit, item, dest):
    rel = item["path"]
    lfs = item.get("lfs")
    want = (lfs or {}).get("oid") if lfs else item.get("oid")
    size = int(item.get("size") or 0)
    target = os.path.join(dest, *rel.split("/"))
    os.makedirs(os.path.dirname(target), exist_ok=True)
    if os.path.isfile(target) and os.path.getsize(target) == size and want and digest(target, bool(lfs)) == want:
        say("    already there, verified: " + rel)
        return target
    url = "https://huggingface.co/%s/resolve/%s/%s" % (repo, commit, urllib.parse.quote(rel))
    part = target + ".part"
    for attempt in range(5):
        try:
            req = urllib.request.Request(url, headers=UA)
            with urllib.request.urlopen(req, timeout=120) as r, open(part, "wb") as f:
                done, last = 0, 0.0
                while True:
                    b = r.read(1 << 20)
                    if not b:
                        break
                    f.write(b)
                    done += len(b)
                    now = time.time()
                    if now - last > 2 and size > 0:
                        last = now
                        sys.stdout.write("\r    %s  %d / %d MB" % (rel, done >> 20, size >> 20)); sys.stdout.flush()
            sys.stdout.write("\n")
            break
        except Exception as e:
            say("    download error (%s), retrying..." % e)
            time.sleep(5 * (attempt + 1))
    else:
        raise RuntimeError("could not download " + url)
    if want:
        got = digest(part, bool(lfs))
        if got != want:
            os.remove(part)
            raise RuntimeError("%s: hash mismatch (expected %s, got %s): deleted, not used" % (rel, want, got))
        say("    %s verified (%s %s)" % (rel, "SHA-256" if lfs else "git SHA-1", want[:16]))
    if os.path.exists(target):
        os.remove(target)
    os.replace(part, target)
    return target


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("-repo", required=True)
    ap.add_argument("-path", default="")
    ap.add_argument("-pattern", action="append", default=[])
    ap.add_argument("-prefer", action="append", default=[])
    ap.add_argument("-dest", required=True)
    ap.add_argument("-one", action="store_true")
    a = ap.parse_args()
    info, _ = get_json("https://huggingface.co/api/models/%s/revision/main" % a.repo)
    commit = info["sha"]
    say("  %s at commit %s" % (a.repo, commit))
    items = tree(a.repo, commit, a.path)
    pats = a.pattern or ["*"]
    sel = [i for i in items if any(fnmatch.fnmatch(i["path"], p) for p in pats)]
    if not sel:
        raise RuntimeError("no file of %s matches %s (folder %s)" % (a.repo, pats, a.path or "/"))
    if a.one:
        best = []
        for group in a.prefer:                 # "-prefer 4x,otf_v2 -prefer 4x": the first group that matches wins
            words = [w.strip().lower() for w in group.split(",") if w.strip()]
            best = [i for i in sel if all(w in i["path"].lower() for w in words)]
            if best:
                break
        sel = [sorted(best or sel, key=lambda i: i["path"])[0]]
    os.makedirs(a.dest, exist_ok=True)
    got = [fetch(a.repo, commit, i, a.dest) for i in sel]
    with open(os.path.join(a.dest, "source.txt"), "w", encoding="utf-8") as f:
        f.write("https://huggingface.co/%s commit %s\n" % (a.repo, commit))
        for i in sel:
            f.write("%s  %s\n" % ((i.get("lfs") or {}).get("oid") or i.get("oid"), i["path"]))
    say("  %d file(s) ready in %s" % (len(got), a.dest))
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except Exception as e:
        say("ERROR " + str(e))
        sys.exit(2)
