#!/usr/bin/env bash
# A real server whose Mods folder has two names: the data folder's Mods is a symbolic link to the game's own Mods
# folder, so the game looks through one folder twice and finds every mod in it twice. A player reported (2026-12-03)
# the doctor saying "vintagedoctor is installed 2 times (1.9.0, 1.9.0)" with the same file listed twice, and offering
# to move "the older one" out, which would have moved the only one. Here the doctor has to count every mod once, still
# find the one mod that really is there twice, say that the folder has two names, and its fix has to move only the
# real older copy. What the game itself wrote and every page are kept in <results folder>/linked.
#
# usage: ci_linked_server.sh <game folder> <the doctor's zip> <results folder>
set +e
VSDIR="$1"; ZIP="$2"; RESULTS="$3"
out="$RESULTS/linked"
data="$PWD/data-linked"
dd="$data/ModData/vintagedoctor"
mkdir -p "$out"
: > "$out/verdict.txt"
FAILS=0

pass() { echo "ok:   $*" | tee -a "$out/verdict.txt"; }
fail() { echo "FAIL: $*" | tee -a "$out/verdict.txt"; FAILS=$((FAILS+1)); }
expect() { if grep -qE -- "$2" "$1" 2>/dev/null; then pass "$3"; else fail "$3 (nothing like \"$2\" in $(basename "$1"))"; fi; }
refute() { if grep -qE -- "$2" "$1" 2>/dev/null; then fail "$3 (\"$2\" is in $(basename "$1"))"; else pass "$3"; fi; }

# ---- the Mods folder: the game's own, with the doctor and three small mods put into it, and the data folder's Mods a link to it
rm -rf "$data"; mkdir -p "$data/ModConfig"
ln -s "$VSDIR/Mods" "$data/Mods"
mods="$VSDIR/Mods"
doctor="$(basename "$ZIP")"
ours="$doctor linkone_1.0.0.zip linkpair_1.0.0.zip linkpair_1.1.0.zip"
cleanup() { for f in $ours; do rm -f "$mods/$f"; done; rm -f "$data/Mods"; }
trap cleanup EXIT
cp "$ZIP" "$mods/"
python3 - "$mods" <<'PY'
import json, sys, zipfile
mods = sys.argv[1]
for name, modid, version in (("linkone_1.0.0.zip", "linkone", "1.0.0"), ("linkpair_1.0.0.zip", "linkpair", "1.0.0"), ("linkpair_1.1.0.zip", "linkpair", "1.1.0")):
    with zipfile.ZipFile(mods + "/" + name, "w") as z:
        z.writestr("modinfo.json", json.dumps({"type": "content", "modid": modid, "name": modid, "version": version,
                                               "authors": ["demonic69"], "dependencies": {"game": "1.22.0"}}))
PY
ls -la "$mods" "$data" > "$out/mods-before.txt" 2>&1

# ---- the server, with its console reading from a pipe so commands can be sent to it
mkfifo "$data/stdin"
exec 3<>"$data/stdin"
(cd "$VSDIR" && exec dotnet VintagestoryServer.dll --dataPath "$data" < "$data/stdin" > "$out/server-console.log" 2>&1) &
pid=$!
for i in $(seq 1 100); do
  [ -f "$dd/startup-checkup.txt" ] && { echo "the check-up after start-up is there (after $((i*3))s)"; break; }
  kill -0 $pid 2>/dev/null || { echo "the server exited early"; break; }
  sleep 3
done
sleep 2

send() { echo "$1" >&3; }
# report <name> <command>: runs a /doctor page and keeps what it printed
report() {
  rm -f "$dd/last-report-server.txt"
  send "$2"
  for i in $(seq 1 45); do [ -s "$dd/last-report-server.txt" ] && break; sleep 1; done
  if [ -s "$dd/last-report-server.txt" ]; then cp "$dd/last-report-server.txt" "$out/$1.txt"; else : > "$out/$1.txt"; fail "no page came back for: $2"; fi
}
gone() { for i in $(seq 1 30); do [ -e "$1" ] || return 0; sleep 1; done; return 1; }

cp "$dd/startup-checkup.txt" "$out/startup-checkup.txt" 2>/dev/null || fail "the doctor made no check-up after start-up"
report page-files "/doctor files"
report page-startup "/doctor startup"

# ---- what the game itself made of the folder (written to its log a few seconds after the fact)
for i in $(seq 1 10); do grep -q "Will search the following paths for mods" "$data/Logs/server-main.log" 2>/dev/null && break; sleep 2; done
grep -n -A4 "Will search the following paths for mods" "$data/Logs/server-main.log" > "$out/game-says.txt" 2>/dev/null
grep -n "Multiple mods share the mod ID\|Found [0-9]* mods" "$data/Logs/server-main.log" >> "$out/game-says.txt" 2>/dev/null
expect "$out/game-says.txt" "Multiple mods share the mod ID 'linkone'" "the game itself found a mod that is there once twice (the folder has two names for it)"

# ---- the doctor counts every mod once
c="$out/startup-checkup.txt"; f="$out/page-files.txt"
refute "$c" "vintagedoctor is installed [0-9]+ times" "check-up: the doctor itself isn't said to be installed twice"
refute "$c" "linkone is installed [0-9]+ times" "check-up: a mod that is there once isn't said to be installed twice"
expect "$c" "linkpair is installed 2 times \(1\.1\.0, 1\.0\.0\)" "check-up: the mod that really is there twice is found, with two copies and not four"
expect "$c" "The game reaches one Mods folder under two names" "check-up: it says that the folder has two names"
expect "$c" "1 mod\(s\) are in the Mods folder more than once" "check-up: of what the game said at start-up, only the real spare copy is a warning"
expect "$c" "The game counted [0-9]+ mod\(s\) twice, because it reaches their folder under two names" "check-up: and the rest is explained as the folder's two names"
refute "$f" "(vintagedoctor|linkone) is installed [0-9]+ times" "the Mods folder page: no mod that is there once is said to be installed twice"
expect "$f" "is the same folder as" "the Mods folder page: it names the two names of the folder"
expect "$f" "linkpair is installed 2 times" "the Mods folder page: the real spare copy"

# ---- the fix moves the real older copy and nothing else
send "/doctor fix doctor:move-duplicates linkpair"
gone "$mods/linkpair_1.0.0.zip" && pass "fix: the older copy of the mod that is there twice was moved out" || fail "fix: the older copy is still there"
[ -e "$mods/linkpair_1.1.0.zip" ] && pass "fix: its newer copy stays" || fail "fix: its newer copy is gone too"
find "$dd/backups" -name "linkpair_1.0.0.zip" 2>/dev/null | grep -q . && pass "fix: the older copy is in the doctor's backups" || fail "fix: the older copy isn't in the doctor's backups"
send "/doctor fix doctor:move-duplicates linkone"
send "/doctor fix doctor:move-duplicates vintagedoctor"
sleep 5
[ -e "$mods/linkone_1.0.0.zip" ] && pass "fix: asked to move the spare copies of a mod that is there once, it moves nothing" || fail "fix: a mod that is there once was moved away"
[ -e "$mods/$doctor" ] && pass "fix: and the doctor's own file stays" || fail "fix: the doctor's own file was moved away"
report page-after "/doctor files"
refute "$out/page-after.txt" "is installed [0-9]+ times" "after the fix nothing is said to be installed more than once"

# ---- stop the server and keep what it wrote
send "/stop"
for i in $(seq 1 30); do kill -0 $pid 2>/dev/null || break; sleep 1; done
kill -9 $pid 2>/dev/null
exec 3>&-
cp "$data/Logs/server-main.log" "$out/server-main.log" 2>/dev/null
ls -la "$mods" > "$out/mods-after.txt" 2>&1
find "$dd/backups" -type f 2>/dev/null | sed "s#$data/##" > "$out/backups.txt"

echo "$FAILS check(s) failed"
[ "$FAILS" -eq 0 ]
