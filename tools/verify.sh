#!/usr/bin/env bash
# Check the game files offline, without starting s&box. The format readers (Code/Formats, plain C# 9 with no s&box
# types) are compiled straight into a small console tool together with tools/verify/*.cs.
# Probes are picked with environment variables; see tools/verify/Program.cs. SKIP_BUILD=1 skips the s&box build.
source "$(dirname "$0")/common.sh"
command -v csc >/dev/null || { echo "csc (Mono) is needed to build the verify tool" >&2; exit 1; }

# s&box has a Vector2, 3 and 4 of its own outside any namespace, which win over a "using" at the top of a file: in the
# mount, but not here, where s&box's types are missing. Inside the namespace the "using" wins in both.
clash="$(awk 'FNR==1 {inside=top=0} /^namespace/ {inside=1} /^using System.Numerics;/ && !inside {top=1}
	top && /(^|[^A-Za-z0-9_.])Vector[234]([^A-Za-z0-9_]|$)/ && !seen[FILENAME]++ {print FILENAME}' "$project"/Code/Formats/*.cs)"
if [ -n "$clash" ]; then
	echo "FAIL \"using System.Numerics;\" must be inside the namespace in: $clash" >&2
	exit 1
fi

[ "${SKIP_BUILD:-}" = 1 ] || build_mount "$project/build"
work="$project/build/verify"
mkdir -p "$work"

lib="$(echo "$sbox"/bin/dotnet/shared/Microsoft.NETCore.App/*/ | awk '{print $1}')"
refs=()
for name in System.Runtime System.Private.CoreLib System.Collections System.Collections.Concurrent System.Linq System.Console \
	System.Memory System.IO.Compression System.Text.RegularExpressions System.Threading System.Threading.Tasks \
	System.Threading.Tasks.Parallel System.Security.Cryptography System.Runtime.Intrinsics System.Numerics.Vectors; do
	[ -f "${lib}${name}.dll" ] && refs+=("-r:${lib}${name}.dll")
done

rm -f "$work/verify.dll" # a failed compile must not run the last one
csc -nologo -nostdlib -noconfig -langversion:9 -optimize+ -target:exe -out:"$work/verify.dll" "${refs[@]}" \
	"$project"/Code/Formats/*.cs "$project"/tools/verify/*.cs | grep -v -E "warning CS170[12]" || true
[ -f "$work/verify.dll" ] || { echo "Verify tool build failed" >&2; exit 1; }
echo '{ "runtimeOptions": { "tfm": "net11.0", "framework": { "name": "Microsoft.NETCore.App", "version": "11.0.0" } } }' > "$work/verify.runtimeconfig.json"

sbox_dotnet "$work/verify.dll" "$tpp" "$gz" "$project" "$survive" "$@"
