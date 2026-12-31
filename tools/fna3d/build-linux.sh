#!/usr/bin/env bash
# Builds external/lib64/libFNA3D.so.0 from external/FNA/lib/FNA3D (github.com/modernuo/FNA3D), against our SDL. Run it from
# the repository in the container that .github/workflows/sdl-natives.yml names (Steam Runtime 3), so that the library also
# loads on older distributions. The submodules external/FNA (recursive) and external/SDL must be there.
#
#   build-linux.sh <output folder>    writes libFNA3D.so.0; copy it to external/lib64 and update libFNA3D.so.0.version
set -euo pipefail

root="$(cd "$(dirname "$0")/../.." && pwd)"
out="${1:?output folder}"
build="$(mktemp -d)"

cmake -S "$root/external/FNA/lib/FNA3D" -B "$build" -DCMAKE_BUILD_TYPE=Release -DCMAKE_SKIP_RPATH=ON \
    "-DCMAKE_C_FLAGS=-ffile-prefix-map=$root/=" \
    "-DSDL3_INCLUDE_DIRS=$root/external/SDL/include" "-DSDL3_LIBRARIES=$root/external/lib64/libSDL3.so.0"
cmake --build "$build" --parallel "$(nproc)"

# the client shares FNA3D's device through this one, which only our fork has
nm -D --defined-only "$build/libFNA3D.so.0" | grep -q FNA3D_SDLGPU_GetTextureEXT

mkdir -p "$out"
cp -L "$build/libFNA3D.so.0" "$out/libFNA3D.so.0"
sha256sum "$out/libFNA3D.so.0"
