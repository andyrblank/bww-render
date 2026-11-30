#!/usr/bin/env bash
# Builds Verovio's C API as a shared library for BwwRender.Verovio.Native, from the pinned release's source.
#
#   native/build-verovio.sh [--source <verovio-6.4.1.tar.gz>] [--out <folder>]
#
# Output (default native/out/): <out>/<rid>/verovio.dll | libverovio.so | libverovio.dylib, and <out>/data/ (Verovio's
# fonts and metrics, which NativeVerovioOptions.ResourcePath must point at). Without --source the tarball is fetched
# from GitHub and checked against VEROVIO_SHA256 below. Needs CMake, a C++17 compiler and Ninja or Make; on Windows run it
# from a shell that has the MSVC tools (a "Developer" prompt, or after vcvars64.bat).
set -euo pipefail

VEROVIO_VERSION=6.4.1
VEROVIO_URL="https://github.com/rism-digital/verovio/archive/refs/tags/version-${VEROVIO_VERSION}.tar.gz"
VEROVIO_SHA256=401e555ab19825d6843f662c8d4e40a310f0f63f349461d24b685d6e32209fbc

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
source_tgz=""; out="$here/out"
while [ $# -gt 0 ]; do
  case "$1" in
    --source) source_tgz="$2"; shift 2 ;;
    --out) out="$2"; shift 2 ;;
    *) echo "unknown argument: $1" >&2; exit 2 ;;
  esac
done

case "$(uname -s)" in
  Linux*) rid="linux-$( [ "$(uname -m)" = aarch64 ] && echo arm64 || echo x64 )"; lib=libverovio.so ;;
  Darwin*) rid="osx-$( [ "$(uname -m)" = arm64 ] && echo arm64 || echo x64 )"; lib=libverovio.dylib ;;
  MINGW*|MSYS*|CYGWIN*) rid=win-x64; lib=verovio.dll ;;
  *) echo "unsupported OS: $(uname -s)" >&2; exit 1 ;;
esac

work="$(mktemp -d)"; trap 'rm -rf "$work"' EXIT
if [ -z "$source_tgz" ]; then
  source_tgz="$work/verovio.tar.gz"
  curl -fsSL "$VEROVIO_URL" -o "$source_tgz"
fi
echo "$VEROVIO_SHA256  $source_tgz" | sha256sum -c - >/dev/null || { echo "checksum mismatch for $source_tgz" >&2; exit 1; }
tar -xzf - -C "$work" < "$source_tgz"   # via stdin: Git Bash tar reads "C:" in a path as a host name
src="$work/verovio-version-${VEROVIO_VERSION}"

# BUILD_AS_LIBRARY builds tools/c_wrapper.cpp into the shared library. MSVC exports nothing from it without
# CMAKE_WINDOWS_EXPORT_ALL_SYMBOLS (c_wrapper.h has no dllexport); see docs/spike.md.
generator=(); command -v ninja >/dev/null && generator=(-G Ninja)
cmake -S "$src/cmake" -B "$work/build" "${generator[@]}" -DCMAKE_BUILD_TYPE=Release \
  -DBUILD_AS_LIBRARY=ON -DNO_HUMDRUM_SUPPORT=ON -DCMAKE_WINDOWS_EXPORT_ALL_SYMBOLS=ON >/dev/null
cmake --build "$work/build" --config Release --parallel

mkdir -p "$out/$rid"
built="$(find "$work/build" -maxdepth 2 -name "$lib" -print -quit)"
[ -n "$built" ] || { echo "$lib was not built" >&2; exit 1; }
cp "$built" "$out/$rid/$lib"
[ "$rid" = "${rid#linux}" ] || strip --strip-unneeded "$out/$rid/$lib"
rm -rf "$out/data"; cp -r "$src/data" "$out/data"
# The LGPL-3.0 (COPYING.LESSER) adds to the GPL-3.0 (COPYING); both go with the library.
cp "$src/COPYING" "$out/VEROVIO-COPYING.txt"
cp "$src/COPYING.LESSER" "$out/VEROVIO-COPYING.LESSER.txt"
echo "Built $out/$rid/$lib and $out/data (Verovio $VEROVIO_VERSION)"
