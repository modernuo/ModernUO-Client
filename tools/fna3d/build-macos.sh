#!/usr/bin/env bash
# Builds external/osx/libFNA3D.0.dylib (arm64 and x86_64) from external/FNA/lib/FNA3D (github.com/modernuo/FNA3D), against our
# SDL. Runs on a Mac; .github/workflows/fna3d-macos.yml does it on GitHub's. The submodules external/FNA (recursive) and
# external/SDL must be there.
#
#   build-macos.sh <output folder>    writes libFNA3D.0.dylib and its .version; copy both to external/osx
set -euo pipefail

root="$(cd "$(dirname "$0")/../.." && pwd)"
out="${1:?output folder}"
build="$(mktemp -d)"
old="$root/external/osx/libFNA3D.0.dylib"
new="$out/libFNA3D.0.dylib"

# FNA3D's CMakeLists sets the oldest system itself (10.9; the linker makes it 11.0 for arm64). With the install rpath, which
# is empty, the library names no folder of the build machine and keeps its @rpath name
cmake -S "$root/external/FNA/lib/FNA3D" -B "$build" -DCMAKE_BUILD_TYPE=Release "-DCMAKE_OSX_ARCHITECTURES=arm64;x86_64" \
    -DCMAKE_BUILD_WITH_INSTALL_RPATH=ON "-DCMAKE_C_FLAGS=-ffile-prefix-map=$root/=" \
    "-DSDL3_INCLUDE_DIRS=$root/external/SDL/include" "-DSDL3_LIBRARIES=$root/external/osx/libSDL3.0.dylib"
cmake --build "$build" --parallel "$(sysctl -n hw.ncpu)"

mkdir -p "$out"
cp -L "$build/libFNA3D.0.dylib" "$new"
# the linker signs only the arm64 half; ad hoc is enough for a library that is not distributed on its own
codesign --force --sign - "$new"

functions() { nm -gU -arch "$2" "$1" | awk '{ print $3 }' | grep '^_FNA3D_' | sort -u; }
for arch in arm64 x86_64; do
    functions "$old" "$arch" > "$build/old.txt"
    functions "$new" "$arch" > "$build/new.txt"
    test "$(wc -l < "$build/old.txt")" -gt 50
    echo "$arch: functions against the committed library"
    diff "$build/old.txt" "$build/new.txt" || true
    test -z "$(comm -23 "$build/old.txt" "$build/new.txt")"
    # the client shares FNA3D's device through this one, which only our fork has
    grep -qx _FNA3D_SDLGPU_GetTextureEXT "$build/new.txt"
    vtool -arch "$arch" -show-build "$new"
done
otool -L "$new"
test "$(otool -D "$new" | tail -1)" = "@rpath/libFNA3D.0.dylib"
otool -l "$new" > "$build/commands.txt"
if grep -q LC_RPATH "$build/commands.txt"; then echo "the library has an rpath" >&2; exit 1; fi
codesign --verify --all-architectures --verbose "$new"

fna="$root/external/FNA"
{
    echo "libFNA3D.0.dylib built from github.com/modernuo/FNA3D $(git config -f "$fna/.gitmodules" submodule.lib/FNA3D.branch) at $(git -C "$fna/lib/FNA3D" rev-parse HEAD)"
    echo "FNA (github.com/modernuo/FNA) at $(git -C "$fna" rev-parse HEAD)"
    echo "Headers and library of github.com/modernuo/SDL at $(git -C "$root/external/SDL" rev-parse HEAD)"
    echo "Built $(date -u +'%Y-%m-%d %H:%M') UTC with tools/fna3d/build-macos.sh (macOS $(sw_vers -productVersion), $(cc --version | head -1))"
    echo "SHA256 $(shasum -a 256 "$new" | cut -d' ' -f1)"
} | tee "$new.version"
