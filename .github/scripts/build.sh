#!/usr/bin/env bash
# Compiles the mod against the game in ./vs and packs it into ./out, then the example and broken mods its tests need, and its test mods ("beside" in base.json) into ./out-beside.
#   build.sh [net10.0]
# The mod's own and not Base's. The second half is Base's (kit/.github/scripts/build.sh) in short.
set -uo pipefail
eval "$(python3 .github/scripts/modcfg.py)" || exit 1
export VINTAGE_STORY="$PWD/vs"
mkdir -p ci
rm -rf out out-beside bin && mkdir -p out out-beside

build() { # project, its log, more
  local project=$1 log=$2; shift 2
  dotnet build "$project" -c Release -p:VintageStoryPath="$PWD/vs" "$@" 2>&1 | tee "ci/$log"
  [ "${PIPESTATUS[0]}" -eq 0 ] && return
  grep -E " error " "ci/$log" | sed -E 's/ \[[^]]*\]$//' | sort -u | head -10 | while read -r line; do echo "::error::$line"; done
  echo "BUILD FAILED ($project)" >&2
  exit 1
}
build "$ASSEMBLY.csproj" build.log

zip="$PWD/out/${MODID}_${VERSION}.zip"
files="modinfo.json scan-reasons.json modicon.png $ASSEMBLY.dll $ASSEMBLY.xml assets"
[ -f bin/Release/Mods/$MODID/moddb.json ] && files="$files moddb.json"
(cd "bin/Release/Mods/$MODID" && zip -qr "$zip" $files) || exit 1
unzip -l "$zip" | tee ci/zip-contents.txt

# The release holds the mod and nothing else, packed as the doctor itself asks of other mods' zips: no test, no harness, modinfo.json at the top, no backslashes
inside=$(unzip -Z1 "$zip")
leaked=$(grep -E 'config/selftest/|Tests|Harness|\\' <<< "$inside")
if [ -n "$leaked" ]; then echo "::error::the released zip holds something it shouldn't: $leaked"; rm -f "$zip"; exit 1; fi
grep -qx "modinfo.json" <<< "$inside" || { echo "::error::modinfo.json is not at the top of the zip"; exit 1; }
if grep -qaF TestHarness "bin/Release/Mods/$MODID/$ASSEMBLY.dll"; then echo "::error::there are tests in the released DLL"; rm -f "$zip"; exit 1; fi

build example/DoctorExample/DoctorExample.csproj build-example.log
for m in Crashy Bags Leaky; do build "tests/mods/Doctor$m/Doctor$m.csproj" "build-${m,,}.log"; done

for d in $BESIDE; do
  build "$(ls "$d"/*.csproj | head -1)" "build-$(basename "$d").log" -o "$PWD/out-beside/built/$d"
  stage=$(mktemp -d)
  cp "$d/modinfo.json" "$stage/" || exit 1
  # its DLL and the libraries it brings, without what the game and the mod itself have: a second copy of those would be loaded too
  for f in "out-beside/built/$d"/*.dll; do
    n=${f##*/}
    [ "$n" = "$ASSEMBLY.dll" ] || [ -e "vs/$n" ] || [ -e "vs/Lib/$n" ] || [ -e "vs/Mods/$n" ] || cp "$f" "$stage/" || exit 1
  done
  ls "$stage"/*.dll > /dev/null 2>&1 || { echo "::error::$d made no DLL"; exit 1; }
  (cd "$stage" && zip -qr "$OLDPWD/out-beside/$(basename "$d").zip" .) || exit 1
  echo "Packed out-beside/$(basename "$d").zip"
done
