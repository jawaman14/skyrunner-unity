#!/usr/bin/env python3
"""Fetch the CC0 assets named in tools/assets/manifest.json from Poly Haven's public API.

    python3 tools/assets/fetch_assets.py            # download what is missing or changed
    python3 tools/assets/fetch_assets.py --check    # list what would be fetched, download nothing

Files land in the manifest's "dir" (unity/Assets/Skyrunner/External/, gitignored), one folder per asset, named
<id>_<map>_<res>.<ext>, and each is checked against the MD5 the API publishes. Then open Unity and run
Skyrunner > Build Scenes: it turns them into terrain layers and the sky. Standard library only.
"""
import argparse
import hashlib
import json
import os
import sys
import urllib.request

API = "https://api.polyhaven.com/files/"
ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
AGENT = {"User-Agent": "skyrunner-asset-fetch/1.0"}


def get_json(url):
    with urllib.request.urlopen(urllib.request.Request(url, headers=AGENT), timeout=60) as r:
        return json.load(r)


def md5(path):
    h = hashlib.md5()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def plan(manifest):
    """(dest, url, md5) for every file the manifest names."""
    out = []
    base = os.path.join(ROOT, manifest["dir"])
    for t in manifest.get("textures", []):
        files = get_json(API + t["id"])
        for m in t["maps"]:
            entry = files[m][t["res"]]["jpg"]
            out.append((os.path.join(base, t["id"], "%s_%s_%s.jpg" % (t["id"], m.lower(), t["res"])), entry["url"], entry["md5"]))
    for h in manifest.get("hdris", []):
        entry = get_json(API + h["id"])["hdri"][h["res"]][h["format"]]
        out.append((os.path.join(base, h["id"], "%s_%s.%s" % (h["id"], h["res"], h["format"])), entry["url"], entry["md5"]))
    return out


def main():
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--check", action="store_true", help="list, download nothing")
    args = ap.parse_args()
    with open(os.path.join(ROOT, "tools", "assets", "manifest.json")) as f:
        manifest = json.load(f)
    seen = set()
    todo = []
    for d, u, s in plan(manifest):  # a texture may serve two roles (tinted apart): fetch it once
        if d not in seen and not (os.path.exists(d) and md5(d) == s):
            todo.append((d, u, s))
        seen.add(d)
    for dest, url, _ in todo:
        print(("would fetch " if args.check else "fetch ") + os.path.relpath(dest, ROOT))
    if args.check:
        return 0
    for dest, url, want in todo:
        os.makedirs(os.path.dirname(dest), exist_ok=True)
        tmp = dest + ".part"
        with urllib.request.urlopen(urllib.request.Request(url, headers=AGENT), timeout=300) as r, open(tmp, "wb") as f:
            while True:
                chunk = r.read(1 << 20)
                if not chunk:
                    break
                f.write(chunk)
        got = md5(tmp)
        if got != want:
            os.remove(tmp)
            print("MD5 mismatch for %s (%s, expected %s)" % (url, got, want), file=sys.stderr)
            return 1
        os.replace(tmp, dest)
    print("ok: %d fetched, all %s present" % (len(todo), manifest["dir"]))
    return 0


if __name__ == "__main__":
    sys.exit(main())
