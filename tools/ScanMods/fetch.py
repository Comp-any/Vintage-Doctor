"""Downloads the newest file of the Mod DB's most downloaded mods: fetch.py <how many> <folder>.
Or every release of one mod, with what the Mod DB says about it: fetch.py all:<mod id> <folder>."""
import json, os, re, sys, urllib.request

def get(url):
    with urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "Vintage Doctor mod scan test"}), timeout=60) as r:
        return r.read()

folder = sys.argv[2]
os.makedirs(folder, exist_ok=True)
if sys.argv[1].startswith("all:"):
    mod = sys.argv[1][4:]
    for r in json.loads(get("https://mods.vintagestory.at/api/mod/" + mod))["mod"]["releases"]:
        print({k: v for k, v in r.items() if k not in ("changelog", "tags")})
        try:
            url = r["mainfile"] if r["mainfile"].startswith("http") else "https://mods.vintagestory.at" + r["mainfile"]
            open(os.path.join(folder, mod + "_" + str(r["modversion"]) + ".zip"), "wb").write(get(url.replace(" ", "%20")))
        except Exception as e:  # noqa: BLE001
            print("   not to be had:", e)
    sys.exit(0)
many = int(sys.argv[1])
mods = [m for m in json.loads(get("https://mods.vintagestory.at/api/mods"))["mods"] if m.get("type") == "mod" and m.get("modidstrs")]
mods.sort(key=lambda m: -(m.get("downloads") or 0))
for m in mods[:many]:
    mod = m["modidstrs"][0]
    try:
        r = json.loads(get("https://mods.vintagestory.at/api/mod/" + mod))["mod"]["releases"][0]
        url = r["mainfile"] if r["mainfile"].startswith("http") else "https://mods.vintagestory.at" + r["mainfile"]
        data = get(url.replace(" ", "%20"))
        open(os.path.join(folder, re.sub(r"[^A-Za-z0-9._-]", "_", mod + "_" + str(r.get("modversion")) + ".zip")), "wb").write(data)
        print(m.get("downloads"), mod, r.get("modversion"), len(data))
    except Exception as e:  # noqa: BLE001  one mod less doesn't matter here
        print("skipped", mod, e)
