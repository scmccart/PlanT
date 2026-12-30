#!/usr/bin/env bash
# End-to-end check of the language server's release path (openspec language-server, task 10.1).
#
# Assembles a fake release from a real server binary with assemble-assets.sh, serves it from a
# local HTTP server, installs it with install.sh, and drives the installed binary through a
# scripted LSP session (lsp_session.py). Nothing is fetched from the internet.
#
# Usage: rust/install/tests/e2e.sh [server-binary]
#   Without an argument, builds the release binary first.

set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
rust="$(cd "${here}/../.." && pwd)"

work="$(mktemp -d)"
server_pid=""
cleanup() {
  if [ -n "$server_pid" ]; then kill "$server_pid" 2>/dev/null || true; fi
  rm -rf -- "$work"
}
trap cleanup EXIT

binary="${1:-}"
if [ -z "$binary" ]; then
  (cd "$rust" && CARGO_TARGET_DIR="${work}/target" cargo build --release --locked -q -p planter-language-server)
  binary="${work}/target/release/planter-language-server"
fi

version="$(sed -n 's/^version = "\(.*\)"/\1/p' "${rust}/Cargo.toml" | head -1)"
# The release gets a number of its own: the workspace version can be one that install.sh refuses,
# because it is from before the rename.
release=99.0.0
assets="${work}/release/download/rust-v${release}"
mkdir -p "$assets" "${work}/release/api"
# Both Linux names carry the real binary, so the install works on either architecture.
cp "$binary" "${assets}/planter-language-server-x86_64-unknown-linux-musl"
cp "$binary" "${assets}/planter-language-server-aarch64-unknown-linux-musl"
echo placeholder >"${assets}/planter-language-server-x86_64-pc-windows-msvc.exe"
"${rust}/install/assemble-assets.sh" "$assets" "${rust}/install" >/dev/null
(cd "$assets" && sha256sum -c --quiet SHA256SUMS)

port_file="${work}/port"
python3 -I -c '
import functools, http.server, sys
handler = functools.partial(http.server.SimpleHTTPRequestHandler, directory=sys.argv[1])
handler.log_message = lambda *args: None
server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), handler)
open(sys.argv[2], "w").write(str(server.server_port))
server.serve_forever()
' "${work}/release" "$port_file" &
server_pid=$!
for _ in $(seq 50); do [ -s "$port_file" ] && break; sleep 0.1; done
url="http://127.0.0.1:$(cat "$port_file")"

PLANTER_LSP_BASE_URL="${url}/download" \
  PLANTER_LSP_API_URL="${url}/api" \
  PLANTER_LSP_NO_PATH=1 \
  PLANTER_INSTALL_DIR="${work}/bin" \
  bash "${rust}/install/install.sh" --version "$release"

installed="${work}/bin/planter-language-server"
[ "$("$installed" --version)" = "planter-language-server ${version}" ]
python3 -I "${here}/lsp_session.py" "$installed" \
  "${rust}/crates/planter-language-server/tests/fixtures/navigation/woodcutter.plant"
