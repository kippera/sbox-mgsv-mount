#!/usr/bin/env bash
# Check the game files offline, without starting s&box. The format readers (Code/Formats, plain C# 9 with no s&box
# types) are compiled straight into a small console tool together with tools/verify/*.cs.
# Probes are picked with environment variables; see tools/verify/Program.cs. SKIP_BUILD=1 skips the s&box build.
source "$(dirname "$0")/common.sh"
command -v csc >/dev/null || { echo "csc (Mono) is needed to build the verify tool" >&2; exit 1; }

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
