#!/usr/bin/env bash
# Assembles a Rust release's language-server assets in place (ADR-0012;
# openspec language-server change, design decision 9).
#
# Usage: assemble-assets.sh <assets-dir> <install-scripts-dir>
#
# <assets-dir> holds the downloaded binaries, one per target, named
# planter-language-server-<target>[.exe]. This script checks that every expected target is present
# and nothing else is, writes SHA256SUMS covering exactly those binaries, and copies install.sh and
# install.ps1 next to them. It fails, naming the problem, rather than producing a partial set.
set -euo pipefail

if [ $# -ne 2 ]; then
  echo "Usage: assemble-assets.sh <assets-dir> <install-scripts-dir>" >&2
  exit 2
fi

assets=$1
scripts=$2

expected=(
  planter-language-server-x86_64-unknown-linux-musl
  planter-language-server-aarch64-unknown-linux-musl
  planter-language-server-x86_64-pc-windows-msvc.exe
)

for name in "${expected[@]}"; do
  if [ ! -f "$assets/$name" ]; then
    echo "Missing language-server binary: $assets/$name" >&2
    exit 1
  fi
done

shopt -s nullglob
for path in "$assets"/*; do
  name=$(basename "$path")
  known=false
  for candidate in "${expected[@]}"; do
    [ "$name" = "$candidate" ] && known=true
  done
  if [ "$known" != true ]; then
    echo "Unexpected file in the assets directory: $name" >&2
    exit 1
  fi
done

(cd "$assets" && sha256sum "${expected[@]}" > SHA256SUMS)
cp "$scripts/install.sh" "$scripts/install.ps1" "$assets/"

echo "Assembled language-server assets in $assets:"
ls -1 "$assets"
