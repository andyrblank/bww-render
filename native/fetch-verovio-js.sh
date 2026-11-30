#!/usr/bin/env bash
# Fetches Verovio's WebAssembly build (the verovio npm package, 6.4.1) for an in-browser page that engraves with it.
#
#   native/fetch-verovio-js.sh [--source <verovio-6.4.1.tgz>] [--out <folder>]
#
# Output (default native/out/verovio-js/): verovio-module.mjs (Verovio compiled to WebAssembly, no Humdrum) and
# verovio.mjs (its toolkit wrapper), unmodified, plus Verovio's licence texts when build-verovio.sh has put them in
# native/out. Without --source the package is fetched from the npm registry and checked against VEROVIO_JS_SHA256.
set -euo pipefail

VEROVIO_VERSION=6.4.1
VEROVIO_JS_URL="https://registry.npmjs.org/verovio/-/verovio-${VEROVIO_VERSION}.tgz"
VEROVIO_JS_SHA256=a8acee77326eca2494f917ea67ded0dce53f14892355ae0c1685128bbcd3ac02

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
source_tgz=""; out="$here/out/verovio-js"
while [ $# -gt 0 ]; do
  case "$1" in
    --source) source_tgz="$2"; shift 2 ;;
    --out) out="$2"; shift 2 ;;
    *) echo "unknown argument: $1" >&2; exit 2 ;;
  esac
done

work="$(mktemp -d)"; trap 'rm -rf "$work"' EXIT
if [ -z "$source_tgz" ]; then
  source_tgz="$work/verovio.tgz"
  curl -fsSL "$VEROVIO_JS_URL" -o "$source_tgz"
fi
echo "$VEROVIO_JS_SHA256  $source_tgz" | sha256sum -c - >/dev/null || { echo "checksum mismatch for $source_tgz" >&2; exit 1; }
tar -xzf - -C "$work" < "$source_tgz"   # via stdin: Git Bash tar reads "C:" in a path as a host name
mkdir -p "$out"
cp "$work/package/dist/verovio-module.mjs" "$work/package/dist/verovio.mjs" "$out/"
for licence in VEROVIO-COPYING.txt VEROVIO-COPYING.LESSER.txt; do
  [ -f "$here/out/$licence" ] && cp "$here/out/$licence" "$out/$licence"
done
printf 'Verovio %s (https://www.verovio.org/), LGPL-3.0: the npm package'"'"'s WebAssembly build, unmodified.\nSource: https://github.com/rism-digital/verovio/tree/version-%s\n' "$VEROVIO_VERSION" "$VEROVIO_VERSION" > "$out/README.txt"
echo "Verovio $VEROVIO_VERSION WebAssembly build in $out"
