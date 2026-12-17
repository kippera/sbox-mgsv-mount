#!/usr/bin/env bash
# Compile the mount and put it where the s&box client loads mounts from.
# Remove it again with: rm -r "<s&box>/mounts/FoxEngine"
source "$(dirname "$0")/common.sh"
build_mount "$project/build"
mkdir -p "$sbox/mounts/FoxEngine"
cp "$project/build/$dll" "$sbox/mounts/FoxEngine/"
rm -rf "$sbox/mounts/FoxEngine/Assets"
cp -r "$project/build/Assets" "$sbox/mounts/FoxEngine/Assets"
echo "Installed to $sbox/mounts/FoxEngine - restart s&box to pick it up"
