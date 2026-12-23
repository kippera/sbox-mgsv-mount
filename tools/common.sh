# Shared by the scripts here. s&box ships its own .NET runtime but no launcher for it,
# so borrow the system's `dotnet` launcher and point it at that runtime.
set -euo pipefail

project="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
sbox="${SBOX_DIR:-$HOME/.local/share/Steam/steamapps/common/sbox}"
library="/run/media/kipper/2tb/SteamLibrary/steamapps/common"
tpp="${TPP_DIR:-$library/MGS_TPP}"
gz="${GZ_DIR:-$library/Metal Gear Solid Ground Zeroes}"
survive="${SURVIVE_DIR:-$library/METAL GEAR SURVIVE}"
dll="package.local.foxengine.dll"

[ -f "$sbox/bin/managed/ProjectBuild.dll" ] || { echo "s&box not found at $sbox (set SBOX_DIR)" >&2; exit 1; }
command -v dotnet >/dev/null || { echo "A system 'dotnet' is needed to launch s&box's build tool" >&2; exit 1; }

runtime="$(mktemp -d)"
trap 'rm -rf "$runtime"' EXIT
cp "$(readlink -f "$(command -v dotnet)")" "$runtime/dotnet"
ln -s "$sbox/bin/dotnet/host" "$runtime/host"
ln -s "$sbox/bin/dotnet/shared" "$runtime/shared"

sbox_dotnet() { DOTNET_ROOT="$runtime" "$runtime/dotnet" "$@"; }

# Compile the mount with s&box's own compiler (same rules, including the API whitelist, the game applies).
build_mount() {
	local out="$1"
	mkdir -p "$out"
	rm -f "$out/$dll"
	# The dictionaries are compiled into the assembly (see tools/embed/dictionaries.py)
	python3 -I "$project/tools/embed/dictionaries.py" "$project"
	(cd "$sbox" && sbox_dotnet bin/managed/ProjectBuild.dll --project "$project/.sbproj" --out "$out") 2>&1 \
		| grep -v -E "NullStaticReferences|Source2Shutdown|ShutdownSource2Logging" || true
	[ -f "$out/$dll" ] || { echo "Build failed" >&2; exit 1; }

	# Shaders compile next to their source (*.shader_c, git-ignored); the build gets only the compiled ones
	find "$project/Assets" -name '*_c' -delete
	(cd "$sbox" && sbox_dotnet bin/managed/ShaderCompiler.dll -slang -assets "$project/Assets") 2>&1 \
		| grep -v -E "NullStaticReferences|Source2Shutdown|ShutdownSource2Logging" || true
	local shader
	for shader in fox fox_ground fox_decal fox_water fox_mist; do
		[ -f "$project/Assets/shaders/$shader.shader_c" ] || { echo "Shader build failed ($shader)" >&2; exit 1; }
	done
	rm -rf "$out/Assets"
	cp -r "$project/Assets" "$out/Assets"
	find "$out/Assets" -name '*.shader' -delete
	rm -rf "$out/Assets/dictionary"
	return 0
}
