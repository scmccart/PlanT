#!/usr/bin/env bash
# Install the Planter language server on Linux.
#
#   curl -fsSL https://raw.githubusercontent.com/scmccart/Planter/main/rust/install/install.sh | bash
#   curl -fsSL <url> | bash -s -- --version 0.4.0
#
# The script picks the binary for this machine's architecture from a Rust
# release (`rust-v<version>`), verifies it against the release's SHA256SUMS,
# and installs it as `planter-language-server` in a user-writable directory.
# It never needs root.
#
# Options and environment:
#   --version X.Y.Z        install that release, 0.4.0 or later (default: the newest stable rust-v* release)
#   PLANTER_LSP_VERSION    same as --version; the flag wins when both are given
#   PLANTER_INSTALL_DIR    install directory (default: $HOME/.local/bin)
#
# Test-only overrides (the install tests point these at a local server):
#   PLANTER_LSP_BASE_URL   download base, replacing https://github.com/scmccart/Planter/releases/download
#   PLANTER_LSP_API_URL    API repository URL, replacing https://api.github.com/repos/scmccart/Planter
#   PLANTER_LSP_ARCH       machine architecture, replacing `uname -m`

set -euo pipefail

readonly BIN_NAME="planter-language-server"
readonly DEFAULT_BASE_URL="https://github.com/scmccart/Planter/releases/download"
readonly DEFAULT_API_URL="https://api.github.com/repos/scmccart/Planter"
readonly OLD_SCRIPTS_URL="https://raw.githubusercontent.com/scmccart/Planter"
readonly SUPPORTED_ARCHES="x86_64, aarch64 (arm64)"

say() { printf 'planter-language-server install: %s\n' "$*"; }
die() {
  printf 'planter-language-server install: error: %s\n' "$*" >&2
  exit 1
}

usage() {
  cat <<'EOF'
Install the Planter language server.

Usage: install.sh [--version X.Y.Z]

  --version X.Y.Z   install the server from the rust-vX.Y.Z release
                    (default: the newest stable rust-v* release)
  -h, --help        show this help

Environment: PLANTER_LSP_VERSION (same as --version), PLANTER_INSTALL_DIR
(install directory, default $HOME/.local/bin).
EOF
}

# Download $1 to the file $2.
fetch() {
  if command -v curl >/dev/null 2>&1; then
    curl -fsSL -o "$2" "$1"
  elif command -v wget >/dev/null 2>&1; then
    wget -q -O "$2" "$1"
  else
    die "neither curl nor wget is installed"
  fi
}

target_for_arch() {
  case "$1" in
    x86_64 | amd64) echo "x86_64-unknown-linux-musl" ;;
    aarch64 | arm64) echo "aarch64-unknown-linux-musl" ;;
    *) die "unsupported architecture '$1'; supported architectures: ${SUPPORTED_ARCHES}" ;;
  esac
}

# Print "<tag> <draft> <prerelease>" for each release in a GitHub releases
# JSON array, whatever its formatting. Escaped quotes inside string values
# (release bodies) never match the key pattern.
release_rows() {
  { grep -oE '"(tag_name|draft|prerelease)"[[:space:]]*:[[:space:]]*("[^"]*"|true|false)' "$1" || true; } |
    sed -E 's/^"([a-z_]+)"[[:space:]]*:[[:space:]]*"?([^"]*)"?$/\1 \2/' |
    awk '
      $1 == "tag_name"   { tag = $2; have_tag = 1 }
      $1 == "draft"      { draft = $2; have_draft = 1 }
      $1 == "prerelease" { pre = $2; have_pre = 1 }
      have_tag && have_draft && have_pre {
        print tag, draft, pre
        have_tag = 0; have_draft = 0; have_pre = 0
      }'
}

# Print the newest stable X.Y.Z among the repository's rust-v* releases.
newest_version() {
  local api_url="$1" dir="$2" page=1 file count versions=""
  while :; do
    file="${dir}/releases-${page}.json"
    fetch "${api_url}/releases?per_page=100&page=${page}" "$file" ||
      die "could not list releases from ${api_url}/releases"
    count="$(release_rows "$file" | wc -l)"
    versions+="$(release_rows "$file" |
      awk '$2 == "false" && $3 == "false" && $1 ~ /^rust-v[0-9]+\.[0-9]+\.[0-9]+$/ { sub(/^rust-v/, "", $1); print $1 }')"$'\n'
    if [ "$count" -lt 100 ] || [ "$page" -ge 50 ]; then
      break
    fi
    page=$((page + 1))
  done
  printf '%s' "$versions" | { grep -E '^[0-9]' || true; } | sort -t. -k1,1n -k2,2n -k3,3n | tail -n 1
}

main() {
  local version="${PLANTER_LSP_VERSION:-}"
  while [ "$#" -gt 0 ]; do
    case "$1" in
      --version)
        [ "$#" -ge 2 ] || die "--version needs a value, for example --version 0.4.0"
        version="$2"
        shift 2
        ;;
      --version=*)
        version="${1#--version=}"
        shift
        ;;
      -h | --help)
        usage
        return 0
        ;;
      *) die "unknown argument '$1' (try --help)" ;;
    esac
  done

  local os
  os="$(uname -s)"
  [ "$os" = "Linux" ] || die "this script installs on Linux only (found ${os}); on Windows use install.ps1"

  local arch target
  arch="${PLANTER_LSP_ARCH:-$(uname -m)}"
  target="$(target_for_arch "$arch")"

  local base_url="${PLANTER_LSP_BASE_URL:-$DEFAULT_BASE_URL}"
  local api_url="${PLANTER_LSP_API_URL:-$DEFAULT_API_URL}"
  base_url="${base_url%/}"
  api_url="${api_url%/}"

  local tmp
  tmp="$(mktemp -d)"
  # shellcheck disable=SC2064 # expand $tmp now: it is local to main
  trap "rm -rf -- '${tmp}'" EXIT

  if [ -n "$version" ]; then
    version="${version#rust-}"
    version="${version#v}"
    [[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] ||
      die "version '${version}' is not of the form X.Y.Z"
  else
    say "looking up the newest Rust release"
    version="$(newest_version "$api_url" "$tmp")"
    [ -n "$version" ] || die "found no stable rust-v* release at ${api_url}/releases"
  fi

  # Releases before 0.4.0 carry the server under its former name.
  if [[ "$version" =~ ^0\.0*[0-3]\. ]]; then
    die "version ${version} is from before the project was renamed from PlanT to Planter, and this script installs 0.4.0 or later; to install it, use the script of that release: ${OLD_SCRIPTS_URL}/rust-v${version}/rust/install/install.sh"
  fi

  local tag="rust-v${version}"
  local asset="${BIN_NAME}-${target}"
  say "installing ${BIN_NAME} ${version} (${target})"

  fetch "${base_url}/${tag}/${asset}" "${tmp}/${asset}" ||
    die "could not download ${asset} from release ${tag}"
  fetch "${base_url}/${tag}/SHA256SUMS" "${tmp}/SHA256SUMS" ||
    die "could not download SHA256SUMS from release ${tag}"

  local expected actual
  expected="$(awk -v a="$asset" '$2 == a || $2 == "*" a { print tolower($1); exit }' "${tmp}/SHA256SUMS")"
  [ -n "$expected" ] || die "SHA256SUMS of release ${tag} has no entry for ${asset}; nothing installed"
  actual="$(sha256sum "${tmp}/${asset}" | awk '{ print $1 }')"
  [ "$expected" = "$actual" ] ||
    die "checksum mismatch for ${asset}: expected ${expected}, got ${actual}; nothing installed"

  local install_dir="${PLANTER_INSTALL_DIR:-${HOME}/.local/bin}"
  mkdir -p -- "$install_dir"
  chmod 755 "${tmp}/${asset}"
  # Copy beside the destination, then rename, so a running server is never
  # overwritten in place.
  cp -- "${tmp}/${asset}" "${install_dir}/.${BIN_NAME}.new"
  mv -f -- "${install_dir}/.${BIN_NAME}.new" "${install_dir}/${BIN_NAME}"
  say "installed ${install_dir}/${BIN_NAME}"

  case ":${PATH}:" in
    *":${install_dir}:"*) ;;
    *) say "${install_dir} is not on your PATH; add it, for example: export PATH=\"${install_dir}:\$PATH\"" ;;
  esac
}

main "$@"
