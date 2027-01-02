#!/usr/bin/env python3
"""Checks that every text a known problem looks for is a text the game can really write.

    python3 tools/check_known.py <game folder> [vintagedoctor.json]

A .NET assembly keeps the texts written in its code as UTF-16, each in one piece (the #US heap), so a message the
game writes with Logger.Error("...") is in its DLL just as it is in the source: whole when it is a format text
("Patch {0} in {1} failed"), in its fixed parts when the code puts it together. Each "match" of the doctor's own
known problems, and each line of its "harmless" list, is looked for in the game's DLLs. One that isn't there means
the game words it differently in this version, or the entry was written from memory: either way it would never
match anything, and nothing would say so.

Entries with "source": "other" are left alone (a message of .NET itself or of a mod), and so are regular
expressions and the list "harmlessFromMods".
"""
import glob, json, os, re, sys


def game_texts(folder):
    blobs = []
    for pattern in ("*.dll", "Lib/*.dll", "Mods/*.dll"):
        for path in sorted(glob.glob(os.path.join(folder, pattern))):
            name = os.path.basename(path)
            # The game's own code: the engine, its API and its three built-in mods.
            if not name.lower().startswith(("vintagestory", "vsessentials", "vssurvivalmod", "vscreativemod")):
                continue
            with open(path, "rb") as f:
                blobs.append((name, f.read()))
    return blobs


def main():
    if len(sys.argv) < 2:
        print(__doc__)
        return 2
    folder = sys.argv[1]
    here = os.path.dirname(os.path.abspath(__file__))
    path = sys.argv[2] if len(sys.argv) > 2 else os.path.join(here, "..", "assets", "vintagedoctor", "config", "vintagedoctor.json")
    data = json.load(open(path, encoding="utf-8"))
    blobs = game_texts(folder)
    if not blobs:
        print("no game DLLs found in " + folder)
        return 2

    def found(text):
        needle = text.encode("utf-16-le")
        return any(needle in blob for _, blob in blobs)

    problems, checked, skipped = [], 0, 0
    ids = set()
    for entry in data.get("knownProblems", []):
        ident = entry.get("id", "?")
        if ident in ids:
            problems.append("%s: the id is used twice" % ident)
        ids.add(ident)
        texts = entry.get("match")
        texts = texts if isinstance(texts, list) else [texts]
        if not entry.get("title") or not texts or not all(isinstance(t, str) and t.strip() for t in texts):
            problems.append("%s: needs a title and a match" % ident)
            continue
        if entry.get("source") == "other" or str(entry.get("regex", "")).lower() == "true":
            skipped += len(texts)
            continue
        for text in texts:
            checked += 1
            if "{" in text or "}" in text:
                problems.append("%s: \"%s\" has a place the game fills in: no line of the log reads like that" % (ident, text))
            elif len(text) < 8:
                problems.append("%s: \"%s\" is too short to mean one message" % (ident, text))
            elif not found(text):
                problems.append("%s: the game has no text \"%s\"" % (ident, text))
    for text in data.get("harmless", []):
        checked += 1
        if not found(text):
            problems.append("harmless: the game has no text \"%s\"" % text)
    skipped += len(data.get("harmlessFromMods", []))

    # The lines a start is measured by (src/Core/LoadTimes.cs). "Entering runphase X" and "Done X" are put together by the game.
    source = open(os.path.join(here, "..", "src", "Core", "LoadTimes.cs"), encoding="utf-8").read()
    source = source[source.index("// load-lines-begin"):source.index("// load-lines-end")]
    lines = [t for t in re.findall(r'"([^"]+)"', source) if " " in t]
    if len(lines) != 14:
        problems.append("load lines: %d found in LoadTimes.cs, not 14" % len(lines))
    for text in lines:
        checked += 1
        parts = ["Entering runphase "] if text.startswith("Entering runphase ") else ["block shape loading"] if text == "Done block shape loading" else [text]
        if not all(found(p) for p in parts):
            problems.append("load lines: the game has no text \"%s\"" % text)

    for p in problems:
        print(p)
    print("%d texts looked for in %d game DLLs (%s), %d left alone, %d problems" % (checked, len(blobs), ", ".join(n for n, _ in blobs), skipped, len(problems)))
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
