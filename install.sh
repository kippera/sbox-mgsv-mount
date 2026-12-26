#!/usr/bin/env bash
# Build the mount from this folder and install it into s&box (Linux).
#   ./install.sh              build and install
#   ./install.sh --uninstall  remove it again
# s&box is found in your Steam libraries; set SBOX_DIR to point at it yourself.
source "$(dirname "$0")/tools/common.sh"
target="$sbox/mounts/FoxEngine"

if [ "${1:-}" = "--uninstall" ]; then
	rm -rf "$target"
	echo "Removed $target"
	exit 0
fi

command -v python3 >/dev/null || { echo "python3 is needed to build the mount" >&2; exit 1; }
echo "Building with s&box at $sbox"
build_mount "$project/build"
mkdir -p "$target"
cp "$project/build/$dll" "$target/"
rm -rf "$target/Assets"
cp -r "$project/build/Assets" "$target/Assets"
echo "Installed to $target - restart s&box to pick it up"
