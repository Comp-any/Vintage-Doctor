#!/usr/bin/env bash
# The search for a bad mod by halves on a real server that is started again for every try. Five small mods are on and one is switched off
# from the beginning; the "trouble" is there when two of the five are loaded together (one of them needs a third). The script answers by
# what the game itself says it loaded. On the way the server is killed right after the mods were switched, killed before there is a world,
# killed in the middle of a try, and started where the world can't be copied. Whatever happens, the game's list of mods that are off has to
# be exactly what it was in the end, and the world must never be opened without its mods before there is a whole copy of it.
# Everything is kept in <results folder>/search.
#
# usage: ci_search_server.sh <game folder> <the doctor's zip> <results folder>
set +e
VSDIR="$1"; ZIP="$2"; RESULTS="$3"
out="$RESULTS/search"
data="$PWD/data-search"
dd="$data/ModData/vintagedoctor"
save="$data/Saves/default.vcdbs"
mkdir -p "$out"
: > "$out/verdict.txt"
FAILS=0; STARTS=0

pass() { echo "ok:   $*" | tee -a "$out/verdict.txt"; }
fail() { echo "FAIL: $*" | tee -a "$out/verdict.txt"; FAILS=$((FAILS+1)); }
note() { echo "      $*" | tee -a "$out/verdict.txt"; }
expect() { if grep -qE -- "$2" "$1" 2>/dev/null; then pass "$3"; else fail "$3 (nothing like \"$2\" in $(basename "$1"))"; fi; }
same() { if [ "$1" = "$2" ]; then pass "$3"; else fail "$3 (\"$1\", not \"$2\")"; fi; }

rm -rf "$data"; mkdir -p "$data/Mods" "$data/ModConfig"
cp "$ZIP" "$data/Mods/"
python3 - "$data/Mods" <<'PY'
import json, sys, zipfile
for modid, needs in (("halfa", None), ("halfb", None), ("halfc", None), ("halfd", "halflib"), ("halflib", None), ("halfoff", None)):
    with zipfile.ZipFile(sys.argv[1] + "/" + modid + ".zip", "w") as z:
        deps = {"game": "1.22.0"}
        if needs: deps[needs] = "1.0.0"
        z.writestr("modinfo.json", json.dumps({"type": "content", "modid": modid, "name": modid, "version": "1.0.0", "authors": ["demonic69"], "dependencies": deps}))
PY

# the list of mods that are off, as it stands on the disk
off() { python3 -c 'import json,sys; print(" ".join(json.load(open(sys.argv[1]))["WorldConfig"].get("DisabledMods") or []))' "$data/serverconfig.json"; }
state() { python3 -c 'import json,sys; print(json.load(open(sys.argv[1])).get(sys.argv[2]))' "$dd/mod-search.json" "$1" 2>/dev/null; }
# what the world holds, as one number: nothing may have been written to it
world() { python3 - "$1" <<'PY'
import hashlib, sqlite3, sys
c = sqlite3.connect("file:" + sys.argv[1] + "?mode=ro", uri=True); h = hashlib.sha256(); n = 0
for table in ("chunk", "mapchunk", "mapregion"):
    for row in c.execute("select position, data from " + table + " order by position"): h.update(repr(row[0]).encode()); h.update(row[1] or b""); n += 1
print(n, h.hexdigest()[:16])
PY
}

# launch: starts the server and goes on at once
launch() {
  STARTS=$((STARTS+1))
  rm -f "$data/stdin" "$dd/startup-checkup.txt" "$data/Logs/server-main.log"
  mkfifo "$data/stdin"
  exec 3<>"$data/stdin"
  (cd "$VSDIR" && exec dotnet VintagestoryServer.dll --dataPath "$data" < "$data/stdin" > "$out/console-$STARTS.log" 2>&1) &
  pid=$!
}
# start: the same, and waits for the world
start() {
  launch
  for i in $(seq 1 100); do [ -f "$dd/startup-checkup.txt" ] && { sleep 1; return 0; }; kill -0 $pid 2>/dev/null || break; sleep 1; done
  fail "start $STARTS never came to a world"; return 1
}
ended() { for i in $(seq 1 "$1"); do kill -0 $pid 2>/dev/null || { wait $pid 2>/dev/null; return 0; }; sleep 1; done; return 1; }
keep() { cp "$data/Logs/server-main.log" "$out/server-main-$STARTS.log" 2>/dev/null; exec 3>&-; }
stop() { echo "/stop" >&3; ended 60 || { note "start $STARTS had to be killed"; kill -9 $pid; wait $pid 2>/dev/null; }; keep; }
crash() { kill -9 $pid; wait $pid 2>/dev/null; keep; }
page() {
  rm -f "$dd/last-report-server.txt"; echo "/doctor search" >&3
  for i in $(seq 1 30); do [ -s "$dd/last-report-server.txt" ] && break; sleep 1; done
  sleep 0.5; cp "$dd/last-report-server.txt" "$out/page-$STARTS$1.txt" 2>/dev/null || fail "no page in start $STARTS"
}
# press <what>: a button of the page; waits until the doctor says it was pressed
press() {
  local n; n=$(grep -c "Fix 'doctor:search' ($1)" "$data/Logs/server-main.log")
  echo "/doctor fix doctor:search $1" >&3
  for i in $(seq 1 30); do [ "$(grep -c "Fix 'doctor:search' ($1)" "$data/Logs/server-main.log")" -gt "$n" ] && return 0; sleep 0.5; done
  fail "the button \"$1\" did nothing in start $STARTS"
}
loaded() { grep -m1 "Mods, sorted by dependency" "$data/Logs/server-main.log" | sed 's/.*dependency: //; s/,//g'; }
has() { case " $(loaded) " in *" $1 "*) return 0;; *) return 1;; esac; }
answer() { if has halfb && has halfd; then echo yes; else echo no; fi; }

# early <n>: a start that is killed as soon as the doctor has written down that it is the n-th for this try
early() {
  launch
  for i in $(seq 1 300); do [ "$(state Starts)" = "$1" ] && break; sleep 0.1; done
  same "$(state Starts)" "$1" "start $1 of the try is written down before there is a world"
  crash; [ -f "$dd/startup-checkup.txt" ] && fail "the kill came after the world was there"
}

BEFORE="halfoff@1.0.0"

# ---- a world that is there already, and a mod the owner has switched off
start; stop
python3 - "$data/serverconfig.json" "$BEFORE" <<'PY'
import json, sys
c = json.load(open(sys.argv[1])); c["WorldConfig"]["DisabledMods"] = [sys.argv[2]]; json.dump(c, open(sys.argv[1], "w"), indent=2)
PY
start
has halfoff && fail "the mod the owner switched off is loaded" || pass "before: the owner's own switched-off mod is off"
page
expect "$out/page-$STARTS.txt" "switching some of your 5 mods off" "the page offers the search among the five mods that are on"

# ---- begun, and killed at once: the list is on the disk already
press begin
crash
same "$(off | tr ' ' '\n' | sort | tr '\n' ' ')" "halfa@1.0.0 halfb@1.0.0 halfc@1.0.0 halfd@1.0.0 halflib@1.0.0 halfoff@1.0.0 " "begun and killed at once: all five are switched off, the owner's stays"
grep -q "  halfd@1.0.0" "$dd/mods-switched-off-for-a-search.txt" && pass "the plain note says which mods it is about" || fail "there is no plain note"

# ---- the world can't be copied: it isn't opened, and everything is on again
w1="$(world "$save")"
export VINTAGEDOCTOR_TEST_NOCOPY="made up: no room"
launch
if ended 90; then pass "no copy: the server stops by itself"; else fail "no copy: the server went on"; kill -9 $pid; fi
keep
unset VINTAGEDOCTOR_TEST_NOCOPY
[ -f "$dd/startup-checkup.txt" ] && fail "no copy: the world was opened all the same" || pass "no copy: it never came to a world"
same "$(world "$save")" "$w1" "no copy: nothing of the world's land was written"
same "$(off)" "$BEFORE" "no copy: the list is exactly what it was"
start; page
has halfa && has halfb && has halfc && has halfd && has halflib && pass "no copy: the next start has all five again" || fail "no copy: not all are loaded: $(loaded)"
expect "$out/page-$STARTS.txt" "couldn't be copied first" "no copy: the page says why"
press again; stop

# ---- the tries, answered by what the game loaded
killed_late=""
w2="$(world "$save")"
for try in $(seq 1 16); do
  start || break
  if [ "$try" = 1 ]; then
    copy="$(ls "$data/Backups"/*before-mod-search.vcdbs 2>/dev/null | head -1)"
    [ -n "$copy" ] && same "$(world "$copy")" "$w2" "the first try: the copy of the world holds all of its land as it was" || fail "the first try: there is no copy of the world"
  fi
  want="$(python3 -c 'import json,sys; print(" ".join(sorted(json.load(open(sys.argv[1]))["On"])))' "$dd/mod-search.json")"
  got="$(loaded | tr ' ' '\n' | grep '^half' | sort | tr '\n' ' ' | sed 's/ $//')"
  same "$got" "$want" "try $(state Try): the game loaded exactly the mods of this try"
  if has halfd && ! has halflib; then fail "a mod was loaded without the one it needs"; fi
  if [ "$try" = 2 ] && [ -z "$killed_late" ]; then
    killed_late=1; t="$(state Try)"; crash; start
    same "$(state Try) $(state Held)" "$t False" "killed in the middle of a try: the same try goes on"
  fi
  page
  press "$(answer)"
  if [ "$(state Active)" = "False" ]; then page "-end"; stop; break; fi
  stop
  if [ "$try" = 3 ] || [ "$try" = 5 ]; then
    t="$(state Try)"; list="$(off)"
    early 1
    if [ "$try" = 5 ]; then
      # once: the next start is the same try again
      start; page "-again"
      same "$(state Try) $(state Held) $(off)" "$t False $list" "killed once before there was a world: the next start is the same try again"
      expect "$out/page-$STARTS-again.txt" "is the trouble still there" "killed once before there was a world: the page asks"
      stop; continue
    fi
    # twice in a row: the start after that has all mods, and asks what it was
    early 2
    same "$(off)" "$BEFORE" "killed twice before there was a world: the list is what it was before the next start"
    start; page "-held"
    has halfa && has halfb && has halfc && has halfd && has halflib && pass "killed twice: all five are loaded" || fail "killed twice: $(loaded)"
    expect "$out/page-$STARTS-held.txt" "never got as far as a world" "killed twice before there was a world: the page says so"
    same "$(off)" "$BEFORE" "killed twice before there was a world: all stay switched on"
    press again; stop
  fi
done
same "$(state Result)" "pair" "the search ends with two mods"
expect "$out/page-$STARTS-end.txt" "It is two mods together: half[bd], and half[bd]" "and names the right two"
expect "$out/page-$STARTS-end.txt" "Needed by them.*halflib" "and what comes along with them"
expect "$out/page-$STARTS-end.txt" "before-mod-search" "and where the copy of the world is"
same "$(ls "$data/Backups"/*before-mod-search.vcdbs | wc -l)" "1" "the world was copied once, not at every try"
same "$(off)" "$BEFORE" "at the end the list is exactly what it was"
[ -e "$dd/mods-switched-off-for-a-search.txt" ] && fail "the plain note is still there" || pass "the plain note is gone"

# ---- given up halfway
start; page
has halfa && has halfb && has halfc && has halfd && has halflib && ! has halfoff && pass "after the search the five are loaded and the owner's is not" || fail "after the search: $(loaded)"
grep -q "switched off for the search" "$dd/startup-checkup.txt" && fail "the check-up still speaks of the search" || pass "the check-up says nothing of a search that is over"
press begin; stop; start
expect "$dd/startup-checkup.txt" "5 mod\(s\) are switched off for the search" "while mods are off the check-up says so"
press no; press end
same "$(off)" "$BEFORE" "given up halfway: the list is exactly what it was"

# ---- what was written down can't be read any more: everything is on again, and the world isn't opened without its mods
press begin
expect "$data/Logs/server-main.log" "loaded at the next start" "a new search has to wait until all mods are loaded again"
stop; start; press begin; stop
echo '{ "Mods": [' > "$dd/mod-search.json"; echo '{' > "$dd/mod-search.json.bak"
launch
if ended 90; then pass "unreadable: the server stops by itself"; else fail "unreadable: the server went on"; kill -9 $pid; fi
keep
same "$(off)" "$BEFORE" "unreadable: the list is exactly what it was"
start; has halfd && ! has halfoff && pass "unreadable: the next start has them all" || fail "unreadable: $(loaded)"
stop

cp "$dd/mod-search.json" "$out/" 2>/dev/null
echo "$STARTS starts, $FAILS check(s) failed" | tee "$out/summary.txt"
[ "$FAILS" -eq 0 ]
