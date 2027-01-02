#!/usr/bin/env bash
# Offline check of the player's scripts (Player/*.csx) against Breen, the engine's script interpreter, with the installed
# s&box's own Breen.dll and script resolver. The passes run side by side:
#   1. Breen compiles every file as one module: syntax, declarations, typed bodies, with the file and line.
#   2. The same as the one joined file the mount really loads (Code/Player/PlayerScript.cs).
#   3. Again with every name from the engine's own script resolver, as at run time: only the types in the game's type
#      library (of a mount's, only those it marks). Every body is compiled at once here, so a refused type in a
#      declaration ("Type 'FoxEngine' is unavailable.", which the engine throws on every call of that method) fails.
#      Not every refused name does: Breen links many only when that line first runs. Pass 5 sees those.
#   4. The joined file without the mount, method bodies left until they run as the engine leaves them: what someone who
#      joins without the mount gets. It must still load.
#   5. Every type and member the scripts use (bound by Roslyn) is looked up in the engine's own script resolver: the gate
#      for refused names ("REFUSED type FoxEngine.Npc.MgsvStance", "GetMember 'X' is unavailable on Y").
# Checks against the build in build/ when there is one, else the installed mount (MGSV_MOUNT_DLL to choose).
# Needs a .NET SDK (DOTNET, default ~/.dotnet/dotnet). Usage: tools/breencheck/check.sh [scripts dir]
set -uo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
assets="${1:-$here/../../Player}"
sbox="${SBOX:-$HOME/.local/share/Steam/steamapps/common/sbox}"
dotnet="${DOTNET:-$HOME/.dotnet/dotnet}"
# One build folder per copy of the checker: two copies sharing one would run whichever was built last
out="${TMPDIR:-/tmp}/breencheck-build-$(printf %s "$here" | md5sum | cut -c1-8)"
"$dotnet" build "$here/breencheck.csproj" -c Release -o "$out" -p:SboxManaged="$sbox/bin/managed" -p:BaseIntermediateOutputPath="$out/obj/" --nologo -v q 2>&1 | grep -E " error " && exit 2
sandbox="$sbox/addons/sandbox/.bin/package.facepunch.sandbox.dll"
mount="${MGSV_MOUNT_DLL:-$here/../../build/package.local.foxengine.dll}"
[ -f "$mount" ] || mount="$sbox/mounts/FoxEngine/package.local.foxengine.dll"
[ -f "$mount" ] || { echo "no mount to check against: run tools/build.sh" >&2; exit 2; }
run() { timeout 300 "$dotnet" "$out/breencheck.dll" "$sbox/bin/managed" "$@" -- "$assets" 2>&1 \
  | grep -v -E "^   at (Breen|System|Program)|^  [0-9]+ x |^loadpaths|^extension types|^  type |^prepared|^using the engine|resolver: Log -> NLog"; }
results="$(mktemp -d)"; trap 'rm -rf "$results"' EXIT
run "$sandbox" "$mount" > "$results/1" &
BREENCK_JOIN=1 run "$sandbox" "$mount" > "$results/2" &
BREENCK_ENGINE=1 BREENCK_ENGINE_NAMES=1 run "$sandbox" "$mount" > "$results/3" &
BREENCK_ENGINE=1 BREENCK_AUDIT=1 run "$sandbox" "$mount" > "$results/5" &
wait
BREENCK_JOIN=1 BREENCK_DEFER=1 BREENCK_ENGINE=1 BREENCK_ENGINE_NAMES=1 run "$sandbox" > "$results/4"
bad=0
report() { echo "== $2"; cat "$results/$1"; grep -q "^$3 OK" "$results/$1" || bad=1; }
report 1 "Breen compile" BREEN
report 2 "Joined, as the mount loads it" BREEN
report 3 "With the engine's names" BREEN
report 4 "Without the mount" BREEN
report 5 "Engine exposure audit" AUDIT
exit $bad
