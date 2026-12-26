# Shared by the scripts here: finds s&box and runs its own .NET tools (the compiler and the shader compiler).
set -euo pipefail

project="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
dll="package.local.foxengine.dll"

# Steam libraries: every "path" in each Steam install's libraryfolders.vdf
steam_libraries() {
	local root vdf
	for root in "$HOME/.local/share/Steam" "$HOME/.steam/steam" "$HOME/.var/app/com.valvesoftware.Steam/.local/share/Steam"; do
		vdf="$root/steamapps/libraryfolders.vdf"
		[ -f "$vdf" ] || continue
		echo "$root"
		sed -n 's/^[[:space:]]*"path"[[:space:]]*"\(.*\)"[[:space:]]*$/\1/p' "$vdf"
	done | awk '!seen[$0]++'
}

find_game() {
	local name="$1" library
	while IFS= read -r library; do
		[ -d "$library/steamapps/common/$name" ] && { echo "$library/steamapps/common/$name"; return 0; }
	done < <(steam_libraries)
	return 0
}

sbox="${SBOX_DIR:-$(find_game sbox)}"
[ -n "$sbox" ] && [ -f "$sbox/bin/managed/ProjectBuild.dll" ] \
	|| { echo "s&box not found in your Steam libraries (set SBOX_DIR to its folder)" >&2; exit 1; }

# The games, for tools/verify.sh only (the mount itself finds them through Steam)
tpp="${TPP_DIR:-$(find_game MGS_TPP)}"
gz="${GZ_DIR:-$(find_game "Metal Gear Solid Ground Zeroes")}"
survive="${SURVIVE_DIR:-$(find_game "METAL GEAR SURVIVE")}"

if [ -x "$sbox/bin/dotnet/dotnet" ]; then
	# s&box ships its own launcher next to its runtime
	sbox_dotnet() { "$sbox/bin/dotnet/dotnet" "$@"; }
else
	# Older s&box: borrow the system launcher and point it at s&box's runtime
	command -v dotnet >/dev/null || { echo "A system 'dotnet' is needed to launch s&box's build tool" >&2; exit 1; }
	runtime="$(mktemp -d)"
	trap 'rm -rf "$runtime"' EXIT
	cp "$(readlink -f "$(command -v dotnet)")" "$runtime/dotnet"
	ln -s "$sbox/bin/dotnet/host" "$runtime/host"
	ln -s "$sbox/bin/dotnet/shared" "$runtime/shared"
	sbox_dotnet() { DOTNET_ROOT="$runtime" "$runtime/dotnet" "$@"; }
fi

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
	for shader in "$project"/Assets/shaders/*.shader; do
		[ -f "${shader}_c" ] || { echo "Shader build failed ($(basename "$shader"))" >&2; exit 1; }
	done
	rm -rf "$out/Assets"
	cp -r "$project/Assets" "$out/Assets"
	find "$out/Assets" -name '*.shader' -delete
	rm -rf "$out/Assets/dictionary"
	return 0
}
