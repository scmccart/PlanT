#!/usr/bin/env bash
# Tests for rust/install/install.sh and rust/install/install.ps1.
#
# Builds a fake release tree (fake binaries, SHA256SUMS, a fake GitHub
# releases API listing) and serves it from a local HTTP server, then runs
# both install scripts against it through their test-only URL overrides.
# Nothing is fetched from the internet. The PowerShell cases run under pwsh
# and are skipped, with a message, only when pwsh is not installed.
#
# Usage: rust/install/tests/run.sh   (from any directory)

set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
install_sh="${here}/../install.sh"
install_ps1="${here}/../install.ps1"

work="$(mktemp -d)"
server_pid=""
cleanup() {
  if [ -n "$server_pid" ]; then kill "$server_pid" 2>/dev/null || true; fi
  rm -rf -- "$work"
}
trap cleanup EXIT

fail_count=0
pass_count=0
pass() {
  pass_count=$((pass_count + 1))
  printf 'ok   %s\n' "$1"
}
fail() {
  fail_count=$((fail_count + 1))
  printf 'FAIL %s\n' "$1"
  if [ -n "${2:-}" ]; then printf '     %s\n' "$2"; fi
  if [ -f "${work}/out" ]; then sed 's/^/     | /' "${work}/out"; fi
}

# --- the fake release tree -------------------------------------------------

root="${work}/root"
mkdir -p "${root}/api" "${root}/download"

targets="x86_64-unknown-linux-musl aarch64-unknown-linux-musl x86_64-pc-windows-msvc"
asset_name() {
  case "$1" in
    *windows*) echo "planter-language-server-$1.exe" ;;
    *) echo "planter-language-server-$1" ;;
  esac
}
binary_content() { printf 'fake planter-language-server %s %s\n' "$1" "$2"; }

# Every rust-v* tag in the listing gets assets, so a script that picks the
# wrong release installs the wrong content rather than failing to download.
for tag in rust-v0.4.0 rust-v0.9.0 rust-v0.10.0 rust-v0.11.0 rust-v0.12.0 rust-v0.8.0; do
  dir="${root}/download/${tag}"
  mkdir -p "$dir"
  for t in $targets; do
    binary_content "$tag" "$t" >"${dir}/$(asset_name "$t")"
  done
  (cd "$dir" && sha256sum planter-language-server-* >SHA256SUMS)
done
# rust-v0.9.0: checksums that do not match its binaries.
(cd "${root}/download/rust-v0.9.0" &&
  sed -E 's/^[0-9a-f]{64}/0000000000000000000000000000000000000000000000000000000000000000/' SHA256SUMS >S &&
  mv S SHA256SUMS)
# rust-v0.8.0: SHA256SUMS with no entry for any binary.
printf '%064d  some-other-file\n' 0 >"${root}/download/rust-v0.8.0/SHA256SUMS"

# The newest stable rust-v* release is 0.10.0: 0.11.0 is a prerelease, 0.12.0
# a draft, dotnet-v and typescript-v releases are newer but not Rust, and
# 0.10.0 must beat 0.9.0 numerically, not as text. A release body quotes a
# "draft": true key to prove string contents are not mistaken for fields.
python3 -I - "${root}/api/releases" <<'PY'
import json, sys
def rel(tag, draft=False, pre=False, body=""):
    return {
        "url": "https://api.github.com/repos/x/y/releases/1",
        "author": {"login": "someone", "id": 1, "type": "User"},
        "tag_name": tag, "name": tag, "draft": draft, "prerelease": pre,
        "assets": [{"name": "SHA256SUMS", "uploader": {"login": "bot"}, "size": 1}],
        "body": body,
    }
releases = [
    rel("typescript-v3.0.0"),
    rel("rust-v0.12.0", draft=True),
    rel("dotnet-v2.0.0", body='not a field: "draft": false, "tag_name": "rust-v9.9.9"'),
    rel("rust-v0.11.0", pre=True),
    rel("rust-v0.9.0"),
    rel("rust-v0.10.0"),
    rel("rust-v0.4.0"),
]
with open(sys.argv[1], "w") as f:
    json.dump(releases, f, indent=2)
PY

# A second listing, in which every release is from before the rename.
mkdir -p "${root}/old-api"
echo '[{"tag_name": "rust-v0.3.0", "draft": false, "prerelease": false}]' >"${root}/old-api/releases"

# --- the server ---------------------------------------------------------------

port_file="${work}/port"
python3 -I - "$root" "$port_file" <<'PY' &
import functools, http.server, sys
root, port_file = sys.argv[1], sys.argv[2]
class Quiet(http.server.SimpleHTTPRequestHandler):
    def log_message(self, *args):
        pass
server = http.server.ThreadingHTTPServer(
    ("127.0.0.1", 0), functools.partial(Quiet, directory=root))
with open(port_file + ".tmp", "w") as f:
    f.write(str(server.server_address[1]))
import os; os.rename(port_file + ".tmp", port_file)
server.serve_forever()
PY
server_pid=$!
for _ in $(seq 1 100); do
  [ -s "$port_file" ] && break
  sleep 0.05
done
[ -s "$port_file" ] || { echo "the test HTTP server did not start" >&2; exit 1; }
url="http://127.0.0.1:$(cat "$port_file")"

export PLANTER_LSP_BASE_URL="${url}/download"
export PLANTER_LSP_API_URL="${url}/api"
export PLANTER_LSP_NO_PATH=1
unset PLANTER_LSP_VERSION PLANTER_LSP_ARCH PLANTER_INSTALL_DIR

# --- helpers --------------------------------------------------------------

# A fresh, not yet created install directory per case.
new_dir() { mktemp -u "${work}/install-XXXXXX"; }

# expect_installed NAME STATUS DIR FILE TAG TARGET
expect_installed() {
  local name="$1" status="$2" dir="$3" file="$4" tag="$5" target="$6"
  if [ "$status" -ne 0 ]; then
    fail "$name" "exit status ${status}, expected 0"
  elif [ ! -f "${dir}/${file}" ]; then
    fail "$name" "${dir}/${file} was not installed"
  elif [ "$(cat "${dir}/${file}")" != "$(binary_content "$tag" "$target")" ]; then
    fail "$name" "installed $(cat "${dir}/${file}"), expected the ${tag} ${target} binary"
  else
    pass "$name"
  fi
}

# expect_refused NAME STATUS DIR PATTERN...
expect_refused() {
  local name="$1" status="$2" dir="$3" pattern
  shift 3
  if [ "$status" -eq 0 ]; then
    fail "$name" "exit status 0, expected non-zero"
    return
  fi
  if [ -e "$dir" ] && [ -n "$(ls -A "$dir")" ]; then
    fail "$name" "${dir} is not empty: $(ls -A "$dir")"
    return
  fi
  for pattern in "$@"; do
    if ! grep -qF -- "$pattern" "${work}/out"; then
      fail "$name" "output does not mention '${pattern}'"
      return
    fi
  done
  pass "$name"
}

# --- install.sh -----------------------------------------------------------

linux=x86_64-unknown-linux-musl
linux_arm=aarch64-unknown-linux-musl

d="$(new_dir)"
s=0; PLANTER_INSTALL_DIR="$d" PLANTER_LSP_ARCH=x86_64 bash "$install_sh" >"${work}/out" 2>&1 || s=$?
expect_installed "install.sh: happy path installs the newest stable rust release" "$s" "$d" planter-language-server rust-v0.10.0 "$linux"
if [ -x "${d}/planter-language-server" ]; then pass "install.sh: installed binary is executable"; else fail "install.sh: installed binary is executable"; fi
if grep -qF "is not on your PATH" "${work}/out"; then pass "install.sh: prints a PATH hint"; else fail "install.sh: prints a PATH hint"; fi

d="$(new_dir)"
s=0; PLANTER_INSTALL_DIR="$d" PLANTER_LSP_ARCH=aarch64 bash "$install_sh" >"${work}/out" 2>&1 || s=$?
expect_installed "install.sh: aarch64 maps to the aarch64 musl binary" "$s" "$d" planter-language-server rust-v0.10.0 "$linux_arm"

d="$(new_dir)"
s=0; PLANTER_INSTALL_DIR="$d" PLANTER_LSP_ARCH=arm64 PATH="${d}:${PATH}" bash "$install_sh" >"${work}/out" 2>&1 || s=$?
expect_installed "install.sh: arm64 maps to the aarch64 musl binary" "$s" "$d" planter-language-server rust-v0.10.0 "$linux_arm"
if grep -qF "is not on your PATH" "${work}/out"; then fail "install.sh: no PATH hint when the directory is on PATH"; else pass "install.sh: no PATH hint when the directory is on PATH"; fi

d="$(new_dir)"
s=0; PLANTER_INSTALL_DIR="$d" PLANTER_LSP_ARCH=x86_64 bash "$install_sh" --version 0.4.0 >"${work}/out" 2>&1 || s=$?
expect_installed "install.sh: pinned version with --version" "$s" "$d" planter-language-server rust-v0.4.0 "$linux"

d="$(new_dir)"
s=0; PLANTER_INSTALL_DIR="$d" PLANTER_LSP_ARCH=x86_64 bash -s -- --version 0.4.0 <"$install_sh" >"${work}/out" 2>&1 || s=$?
expect_installed "install.sh: pinned version piped to bash -s -- --version" "$s" "$d" planter-language-server rust-v0.4.0 "$linux"

d="$(new_dir)"
s=0; PLANTER_INSTALL_DIR="$d" PLANTER_LSP_ARCH=x86_64 PLANTER_LSP_VERSION=0.4.0 bash "$install_sh" >"${work}/out" 2>&1 || s=$?
expect_installed "install.sh: pinned version with PLANTER_LSP_VERSION" "$s" "$d" planter-language-server rust-v0.4.0 "$linux"

d="$(new_dir)"
s=0; PLANTER_INSTALL_DIR="$d" PLANTER_LSP_ARCH=x86_64 bash "$install_sh" --version 0.9.0 >"${work}/out" 2>&1 || s=$?
expect_refused "install.sh: checksum mismatch installs nothing" "$s" "$d" "checksum mismatch" "planter-language-server-${linux}"

d="$(new_dir)"
s=0; PLANTER_INSTALL_DIR="$d" PLANTER_LSP_ARCH=x86_64 bash "$install_sh" --version 0.8.0 >"${work}/out" 2>&1 || s=$?
expect_refused "install.sh: missing checksum entry installs nothing" "$s" "$d" "no entry for planter-language-server-${linux}"

d="$(new_dir)"
s=0; PLANTER_INSTALL_DIR="$d" PLANTER_LSP_ARCH=riscv64 bash "$install_sh" >"${work}/out" 2>&1 || s=$?
expect_refused "install.sh: unsupported architecture names it and the supported ones" "$s" "$d" "riscv64" "x86_64" "aarch64"

d="$(new_dir)"
s=0; PLANTER_INSTALL_DIR="$d" PLANTER_LSP_ARCH=x86_64 bash "$install_sh" --version 1.0 >"${work}/out" 2>&1 || s=$?
expect_refused "install.sh: malformed version is refused" "$s" "$d" "X.Y.Z"

d="$(new_dir)"
s=0; PLANTER_INSTALL_DIR="$d" PLANTER_LSP_ARCH=x86_64 bash "$install_sh" --version 0.3.0 >"${work}/out" 2>&1 || s=$?
expect_refused "install.sh: a version from before the rename names its own script" "$s" "$d" "before the project was renamed" "/rust-v0.3.0/rust/install/install.sh"

# Until 0.4.0 is released, the newest release is one from before the rename.
d="$(new_dir)"
s=0; PLANTER_LSP_API_URL="${url}/old-api" PLANTER_INSTALL_DIR="$d" PLANTER_LSP_ARCH=x86_64 bash "$install_sh" >"${work}/out" 2>&1 || s=$?
expect_refused "install.sh: a newest release from before the rename is refused" "$s" "$d" "/rust-v0.3.0/rust/install/install.sh"

# --- install.ps1 ------------------------------------------------------------

if ! command -v pwsh >/dev/null 2>&1; then
  echo "SKIP install.ps1 cases: pwsh is not installed"
else
  windows=x86_64-pc-windows-msvc
  exe=planter-language-server.exe
  ps() { pwsh -NoProfile -NonInteractive "$@"; }

  d="$(new_dir)"
  s=0; PLANTER_INSTALL_DIR="$d" PLANTER_LSP_ARCH=AMD64 ps -File "$install_ps1" >"${work}/out" 2>&1 || s=$?
  expect_installed "install.ps1: happy path installs the newest stable rust release" "$s" "$d" "$exe" rust-v0.10.0 "$windows"

  d="$(new_dir)"
  s=0; PLANTER_INSTALL_DIR="$d" PLANTER_LSP_ARCH=AMD64 ps -Command "Get-Content -Raw -Path '${install_ps1}' | Invoke-Expression" >"${work}/out" 2>&1 || s=$?
  expect_installed "install.ps1: happy path through Invoke-Expression" "$s" "$d" "$exe" rust-v0.10.0 "$windows"

  d="$(new_dir)"
  s=0; PLANTER_INSTALL_DIR="$d" PLANTER_LSP_ARCH=AMD64 ps -File "$install_ps1" -Version 0.4.0 >"${work}/out" 2>&1 || s=$?
  expect_installed "install.ps1: pinned version with -Version" "$s" "$d" "$exe" rust-v0.4.0 "$windows"

  d="$(new_dir)"
  s=0; PLANTER_INSTALL_DIR="$d" PLANTER_LSP_ARCH=AMD64 ps -Command "& ([scriptblock]::Create((Get-Content -Raw -Path '${install_ps1}'))) -Version 0.4.0" >"${work}/out" 2>&1 || s=$?
  expect_installed "install.ps1: pinned version through a script block" "$s" "$d" "$exe" rust-v0.4.0 "$windows"

  d="$(new_dir)"
  s=0; PLANTER_INSTALL_DIR="$d" PLANTER_LSP_ARCH=AMD64 PLANTER_LSP_VERSION=0.4.0 ps -File "$install_ps1" >"${work}/out" 2>&1 || s=$?
  expect_installed "install.ps1: pinned version with PLANTER_LSP_VERSION" "$s" "$d" "$exe" rust-v0.4.0 "$windows"

  d="$(new_dir)"
  s=0; PLANTER_INSTALL_DIR="$d" PLANTER_LSP_ARCH=AMD64 ps -File "$install_ps1" -Version 0.9.0 >"${work}/out" 2>&1 || s=$?
  expect_refused "install.ps1: checksum mismatch installs nothing" "$s" "$d" "checksum mismatch" "planter-language-server-${windows}.exe"

  d="$(new_dir)"
  s=0; PLANTER_INSTALL_DIR="$d" PLANTER_LSP_ARCH=AMD64 ps -File "$install_ps1" -Version 0.8.0 >"${work}/out" 2>&1 || s=$?
  expect_refused "install.ps1: missing checksum entry installs nothing" "$s" "$d" "no entry for planter-language-server-${windows}.exe"

  d="$(new_dir)"
  s=0; PLANTER_INSTALL_DIR="$d" PLANTER_LSP_ARCH=ARM64 ps -File "$install_ps1" >"${work}/out" 2>&1 || s=$?
  expect_refused "install.ps1: unsupported architecture names it and the supported ones" "$s" "$d" "ARM64" "AMD64"

  d="$(new_dir)"
  s=0; PLANTER_INSTALL_DIR="$d" PLANTER_LSP_ARCH=AMD64 ps -File "$install_ps1" -Version 0.3.0 >"${work}/out" 2>&1 || s=$?
  expect_refused "install.ps1: a version from before the rename names its own script" "$s" "$d" "before the project was renamed" "/rust-v0.3.0/rust/install/install.ps1"

  d="$(new_dir)"
  s=0; PLANTER_LSP_API_URL="${url}/old-api" PLANTER_INSTALL_DIR="$d" PLANTER_LSP_ARCH=AMD64 ps -File "$install_ps1" >"${work}/out" 2>&1 || s=$?
  expect_refused "install.ps1: a newest release from before the rename is refused" "$s" "$d" "/rust-v0.3.0/rust/install/install.ps1"
fi

rm -f "${work}/out"
echo
echo "${pass_count} passed, ${fail_count} failed"
[ "$fail_count" -eq 0 ]
