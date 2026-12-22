#!/usr/bin/env bash
# Resolves the tier-2 benchmark reference commit and prints its full SHA on stdout.
#
# Usage: resolve-reference.sh <pin-file> [override-ref]
#
# With no override (every scheduled run), the pin file must hold exactly one full 40-character
# commit SHA: anything else - a short SHA, a branch name, a typo - fails, so what the gate
# measures against can only change through a reviewed edit to the pin. A manual dispatch may pass
# any ref git can resolve (SHA, tag, branch) as the override, for one-off comparisons. Either way
# the commit must be reachable from the default branch ($DEFAULT_BRANCH_REF, default origin/main).
# See openspec/changes/archive/2026-12-21-benchmark-same-runner-comparison/design.md, decisions 2 and 4.
#
# Exit codes: 0 = resolved; 1 = invalid pin or unresolvable ref; 2 = usage error.
set -euo pipefail

if [ $# -lt 1 ] || [ $# -gt 2 ]; then
  echo "Usage: resolve-reference.sh <pin-file> [override-ref]" >&2
  exit 2
fi

pin_file=$1
override=${2:-}

if [ -n "$override" ]; then
  ref=$override
  source="dispatch input"
else
  if [ ! -f "$pin_file" ]; then
    echo "Reference pin file not found: $pin_file" >&2
    exit 1
  fi
  ref=$(tr -d '[:space:]' < "$pin_file")
  if ! [[ $ref =~ ^[0-9a-f]{40}$ ]]; then
    echo "Reference pin '$pin_file' must hold one full 40-character lowercase commit SHA; found '$ref'." >&2
    exit 1
  fi
  source="pin file $pin_file"
fi

if ! sha=$(git rev-parse --verify --quiet "${ref}^{commit}"); then
  echo "Reference '$ref' (from $source) does not resolve to a commit in this clone." >&2
  exit 1
fi

# The reference tree is built and run, and building runs its MSBuild code. Only commits that
# already landed on the default branch may be built here, so a dispatch input cannot bring
# unreviewed code into a job that holds a write token and saves the shared NuGet cache.
default_ref=${DEFAULT_BRANCH_REF:-origin/main}
if ! git merge-base --is-ancestor "$sha" "$default_ref" 2>/dev/null; then
  echo "Reference '$ref' (from $source) resolved to $sha, which is not reachable from $default_ref; only landed commits may be used as a reference." >&2
  exit 1
fi

echo "Reference '$ref' (from $source) resolved to $sha" >&2
echo "$sha"
