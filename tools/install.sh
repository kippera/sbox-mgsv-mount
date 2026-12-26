#!/usr/bin/env bash
# Kept for the existing workflow: the installer lives at the top of the project.
exec "$(dirname "$0")/../install.sh" "$@"
