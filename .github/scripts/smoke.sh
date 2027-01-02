#!/usr/bin/env bash
# Starts real servers with what build.sh made and judges what the tests on them say. Results in ci/<round>/.
#
#   smoke.sh          "alone": a healthy server with the doctor, its two example mods and, when EXTRA_MODS names some (Mod DB ids with commas between), a few real mods
#   smoke.sh sick     a server full of the things that go wrong in real Mods folders (tools/ci_sick_server.py and tests/mods): the doctor has to find each, and its fixes are used for real
#   smoke.sh linked   a server whose Mods folder has two names (tools/ci_linked_server.sh)
#   smoke.sh search   the search for a bad mod, on a server that is started and killed again and again (tools/ci_search_server.sh): about eight minutes
#   smoke.sh doctor   sick, linked and search, one after the other: all that "alone" leaves out (for Base's before-push.py)
#
# The mod's own and not Base's. SELFTEST_ONLY has the tests to run when it isn't all of them (try.py only=...).
set -uo pipefail
ROUND=${1:-alone}
if [ "$ROUND" = doctor ]; then
  all=0
  for r in sick linked search; do bash "$0" $r || all=1; done
  exit $all
fi
eval "$(python3 .github/scripts/modcfg.py)" || exit 1
ROOT=$PWD
OUT=$ROOT/ci/$ROUND
ZIP=$(ls "$PWD"/out/*.zip 2>/dev/null | head -1)
[ -n "$ZIP" ] || { echo "::error::no mod zip in out/"; exit 1; }
rm -rf "$OUT" && mkdir -p "$OUT"
fail() { echo "::error::($ROUND) $1"; echo "FAILED: $1" >> "$OUT/verdict-of-round.txt"; bad=1; }
bad=0

if [ "$ROUND" = linked ] || [ "$ROUND" = search ]; then
  # (a game folder of its own: the first puts mods into the game's own Mods folder)
  rm -rf vsdata-game && mkdir vsdata-game && cp -al "$(readlink -f vs)/." vsdata-game/ || exit 1
  rm -rf "data-$ROUND"
  # (only against one that hangs: about eight minutes on GitHub, over fifteen in a session with others at work)
  timeout 1800 bash "tools/ci_${ROUND}_server.sh" "$ROOT/vsdata-game" "$ZIP" "$ROOT/ci" > "$OUT/script.log" 2>&1
  rm -rf vsdata-game "data-$ROUND"
  cat "$OUT/verdict.txt"
  [ -s "$OUT/verdict.txt" ] || fail "it never ran"
  [ "$ROUND" != search ] || [ -s "$OUT/summary.txt" ] || fail "the search never came to its end"
  grep "^FAIL" "$OUT/verdict.txt" | head -10 | while read -r line; do echo "::error::($ROUND) $line"; done
  grep -q "^FAIL" "$OUT/verdict.txt" && fail "it has failures"
  [ $bad = 0 ] && echo PASSED
  exit $bad
fi

DATA=$ROOT/vsdata-$ROUND
CMDS=$ROOT/server-commands-$ROUND.txt
LOG=$OUT/server-console.log
rm -rf "$DATA" && mkdir -p "$DATA/Mods" "$DATA/ModConfig"
cp "$ZIP" out-beside/*.zip "$DATA/Mods/"   # the doctor from its zip, as a player would install it
if [ "$ROUND" = sick ]; then
  for m in Crashy Bags Leaky; do cp -r "tests/mods/Doctor$m/bin/Release/doctor${m,,}" "$DATA/Mods/" || exit 1; done
  cp -r tests/mods/doctorsick "$DATA/Mods/"
  python3 tools/ci_sick_server.py "$DATA" "$ROOT/vs" || exit 1
else
  cp -r example/DoctorExample/bin/Release/doctorexample example/doctorexamplejson "$DATA/Mods/" || exit 1
  echo '{ "SelfTestOnStart": true }' > "$DATA/ModConfig/vintagedoctor.json"
  if [ -n "${EXTRA_MODS:-}" ]; then
    ids=$(echo "$EXTRA_MODS" | tr -d ' ')
    curl -fsSL "https://mods.vintagestory.at/api/v2/mods/install-information?ids=${ids}&gv=${VS_VERSION}" -o "$OUT/extra.json" || echo '{}' > "$OUT/extra.json"
    python3 - "$OUT/extra.json" "$DATA/Mods" <<'PY'
import json, sys, urllib.request
for mod, r in json.load(open(sys.argv[1])).get("data", {}).items():
    if "fileUrl" not in r: print("no file for", mod, r); continue
    url = r["fileUrl"] if r["fileUrl"].startswith("http") else "https://mods.vintagestory.at" + r["fileUrl"]
    dest = sys.argv[2] + "/" + r["fileName"]
    try: urllib.request.urlretrieve(url, dest); print("added", mod, "->", dest)
    except Exception as e: print("could not download", mod, e)
PY
  fi
fi
ls -la "$DATA/Mods" | tee "$OUT/mods.txt"

export BASE_SELFTEST=1
running() { pgrep -f "VintagestoryServer.dll --dataPath $DATA" > /dev/null; }
wait_for() { # what has to be so (a command), seconds: 1 when the time is up, 2 when the server is gone
  local until=$((SECONDS + $2))
  while [ $SECONDS -lt $until ]; do eval "$1" && return 0; running || return 2; sleep 1; done
  return 1
}
said() { grep -qE "$1" "$DATA"/Logs/server-main.log 2>/dev/null; }
: > "$CMDS"
(cd vs && tail -f "$CMDS" | dotnet VintagestoryServer.dll --dataPath "$DATA" > "$LOG" 2>&1) &
for _ in $(seq 1 50); do running && break; sleep 0.2; done
# The tests look at what the check-up after start-up left behind, so that comes first
if wait_for '[ -f "$DATA/ModData/vintagedoctor/startup-checkup.txt" ]' 600; then
  sleep 1
  echo "$SELFTEST" >> "$CMDS"
  wait_for 'said "SELFTEST (PASS|FAIL) \("' 600 || fail "the self test never finished"
  sleep 6   # the answers to /doctor typed in the console, which the tests do last
else
  fail "the server did not start, or the doctor made no check-up after start-up"
fi
echo "/stop" >> "$CMDS"
wait_for 'false' 90
running && { echo "::warning::the server did not stop by itself"; pkill -f "VintagestoryServer.dll --dataPath $DATA"; }
pkill -f "tail -f $CMDS"

mkdir -p "$OUT/server-logs"
cp "$DATA"/Logs/server-main.log "$DATA"/Logs/*crash* "$OUT/server-logs/" 2>/dev/null
# What the game wrote about making land (the doctor reads this file: its real wording is what counts)
head -c 300000 "$DATA/Logs/server-worldgen.log" > "$OUT/server-logs/server-worldgen.log" 2>/dev/null
# Which of the server's logs got the full text of a broken formatting tag (the game's VerboseDebug line)
grep -n -A2 "Found closing tag" "$DATA"/Logs/*.log > "$OUT/tag-lines.txt" 2>/dev/null
cp "$DATA"/ModData/vintagedoctor/*.txt "$DATA"/ModData/vintagedoctor/*.json "$DATA/ModConfig/vintagedoctor.json" "$OUT/" 2>/dev/null
cp -r "$DATA/ModData/vintagedoctor/selftest" "$OUT/selftest" 2>/dev/null
rm -rf "$OUT"/selftest/fixture-* "$OUT"/selftest/inner-real.zip
ls -la "$DATA/Mods" > "$OUT/mods-after.txt"
find "$DATA/ModData/vintagedoctor/backups" -type f 2>/dev/null | sed "s#$DATA/##" > "$OUT/backups.txt"

main=$OUT/server-logs/server-main.log
grep -hE "SELFTEST (FAILED|PASS|FAIL)" "$main"
grep -qE "SELFTEST PASS \(" "$main" || fail "the self test did not pass"
# The game writes an answer in the console to its log as a text with places for values
grep -q "failed formatting" "$main" && fail "the game's log couldn't write something the doctor handed it (failed formatting)"
if [ -z "${SELFTEST_ONLY:-}" ]; then
  # Tests that vanish don't fail. (There are 574 and 162 on the two servers.)
  [ "$(grep -cE "SELFTEST (ok|FAILED):" "$main")" -ge "$([ "$ROUND" = sick ] && echo 160 || echo 570)" ] || fail "fewer checks than there should be"
  if [ "$ROUND" = sick ]; then
    # The order in which a closing server clears its mods up and saves: what the note about data lost on closing stands on
    grep -h "\[doctorleaky\] \(clearing up\|the world is being saved\)" "$main" | tail -2 > "$OUT/close-order.txt"
    head -1 "$OUT/close-order.txt" | grep -q "clearing up" && tail -1 "$OUT/close-order.txt" | grep -q "the ledger has gone" || fail "a closing server no longer clears mods up before it saves, or the sick server did not close (close-order.txt)"
    # The check-up has a card that says "leaves out {0}", which the log once couldn't write
    grep -q "leaves out {0}" "$main" || fail "the check-up asked for in the console isn't in the log, or its curly brackets aren't as they should be"
    grep -q "leaves out {{0}}" "$main" && fail "the console's check-up is in the log with its curly brackets written twice"
  fi
fi
[ $bad = 0 ] && echo PASSED | tee "$OUT/verdict-of-round.txt"
exit $bad
