#!/bin/bash
# Builds, tests and publishes the native Apple silicon client. One command, run from anywhere:
#   bash tools/macos/build.sh [step ...]      (default: all)
# Steps, in the order "all" runs them:
#   check    the Mac, the tools and the submodules; prints the versions to record
#   shaders  compiles every committed Metal shader as a check; needs Xcode, and "all" leaves it out without it
#   natives  cuo_mp3, the MP3 decoder (the other libraries are committed in external/osx)
#   build    Release client with dev tools (bin/Release/net11.0) and without (bin/Release-nodev/net11.0)
#   publish  NativeAOT osx-arm64, without dev tools like a release, into bin/publish-osx-arm64
#   verify   the published files: architecture, signature, libraries
#   test     both test projects; prints their totals. Last, so that a failed test still leaves a client
# The guide is docs/dev/macos.md. Written for the bash 3.2 that macOS ships.
set -euo pipefail

root="$(cd "$(dirname "$0")/../.." && pwd)"
client="$root/src/ClassicUO.Client/ClassicUO.Client.csproj"
publish="$root/bin/publish-osx-arm64"

die() { echo "build.sh: $*" >&2; exit 1; }
say() { echo; echo "== $*"; }

check() {
  say "check"
  [ "$(uname -s)" = "Darwin" ] || die "this is $(uname -s); this script is for macOS"
  # a shell under Rosetta reports x86_64 on Apple silicon and would start x64 tools
  [ "$(sysctl -n sysctl.proc_translated 2>/dev/null || echo 0)" != "1" ] || die "this shell runs under Rosetta; start a native arm64 terminal"
  [ "$(uname -m)" = "arm64" ] || die "this Mac is $(uname -m); only Apple silicon (arm64) is supported"

  local missing=0
  need() { echo "  missing: $1" >&2; missing=1; }
  xcrun --find clang >/dev/null 2>&1 || need "Apple's command line tools: xcode-select --install"
  command -v cmake >/dev/null 2>&1 || need "cmake: see Prerequisites in docs/dev/macos.md"
  if ! command -v dotnet >/dev/null 2>&1; then
    need ".NET 11 SDK for macOS Arm64: https://dotnet.microsoft.com/download"
  elif ! (cd "$root" && dotnet --version >/dev/null 2>&1); then
    need "a .NET SDK that satisfies global.json (installed: $(cd / && dotnet --list-sdks | tr '\n' ';'))"
  else
    local info
    info="$(cd "$root" && dotnet --info)"
    case "$info" in *osx-arm64*) ;; *) need "the Arm64 .NET SDK (this dotnet is not osx-arm64): $(command -v dotnet)" ;; esac
  fi
  local f
  for f in external/FNA/FNA.Core.csproj external/FNA/lib/SDL3-CS/SDL3/SDL3.Legacy.cs external/FNA/lib/FAudio/csharp/FAudio.cs external/FileEmbed/FileEmbed/FileEmbed.csproj; do
    [ -f "$root/$f" ] || { need "submodules: git submodule update --init --recursive"; break; }
  done
  [ "$missing" = 0 ] || die "install what is missing above, then run this again"

  echo "machine: $(uname -m), $(sysctl -n machdep.cpu.brand_string), $(($(sysctl -n hw.memsize) / 1073741824)) GB"
  echo "macOS:   $(sw_vers -productVersion) ($(sw_vers -buildVersion))"
  echo "SDK:     .NET $(cd "$root" && dotnet --version), macOS SDK $(xcrun --show-sdk-version), $(xcrun clang --version | sed -n 1p)"
  echo "commit:  $(git -C "$root" rev-parse --short HEAD 2>/dev/null || echo unknown)"
}

natives() {
  say "natives"
  bash "$root/src/native/cuo_mp3/build-macos.sh"
}

build() {
  say "build (dev tools)"
  dotnet build "$client" -c Release -v q -clp:ErrorsOnly
  say "build (no dev tools)"
  dotnet build "$client" -c Release -p:CuoDevTools=false -v q -clp:ErrorsOnly
}

# the compiler is in Xcode, not in the command line tools; Xcode 26 has a stand-in for it until its toolchain is loaded
has_metal() { xcrun -sdk macosx metal --version >/dev/null 2>&1; }

# The client gives the text to Metal when it runs, so nothing here is shipped: it only shows an error before a player sees it.
shaders() {
  say "shaders"
  has_metal || die "no Metal compiler: it comes with Xcode (Xcode 26: also xcodebuild -downloadComponent MetalToolchain)"
  local work f name count=0 failed=0
  work="$(mktemp -d)"
  for f in "$root"/src/ClassicUO.Graphics.SdlGpu/Shaders/compiled/*.msl "$root"/src/Uo.Render/Shaders/compiled/*.msl; do
    [ -f "$f" ] || die "no shaders at $f"
    name="$(basename "$f" .msl)"
    # the compiler goes by the extension
    cp "$f" "$work/$name.metal"
    xcrun -sdk macosx metal -c "$work/$name.metal" -o "$work/$name.air" || { echo "  failed: ${f#"$root"/}" >&2; failed=$((failed + 1)); }
    count=$((count + 1))
  done
  rm -rf "$work"
  [ "$failed" = 0 ] || die "$failed of $count shaders do not compile"
  echo "ok: $count shaders"
}

run_tests() {
  local failed=0 p
  for p in ClassicUO.UnitTests Uo.Converter.Tests; do
    say "test $p"
    # both projects run even when the first one fails
    dotnet test "$root/tests/$p" -c Release --logger "console;verbosity=minimal" || failed=1
  done
  [ "$failed" = 0 ] || die "tests failed (above)"
}

publish_client() {
  say "publish"
  # an earlier publish may hold a tester's settings and profiles: keep it, under another name
  if [ -d "$publish" ]; then
    local old
    old="$publish.$(date +%Y%m%d-%H%M%S)"
    mv "$publish" "$old"
    echo "the previous publish is now $old"
  fi
  dotnet publish "$client" -c Release -r osx-arm64 -p:CuoDevTools=false -o "$publish" -v q -clp:ErrorsOnly
}

verify() {
  say "verify"
  [ -f "$publish/cuo" ] || die "no $publish/cuo; run the publish step first"
  file "$publish/cuo"
  [ "$(lipo -archs "$publish/cuo")" = "arm64" ] || die "cuo is not an arm64-only executable: $(lipo -archs "$publish/cuo")"
  [ -x "$publish/cuo" ] || die "cuo is not executable"
  local f
  for f in libSDL3.0.dylib libFNA3D.0.dylib libFAudio.0.dylib; do
    [ -f "$publish/$f" ] || die "$f is missing from the publish folder"
  done
  for f in "$publish/cuo" "$publish"/*.dylib; do
    lipo "$f" -verify_arch arm64 || die "$(basename "$f") has no arm64 code"
    # Apple silicon kills a process that loads unsigned or changed code
    # arm64 only: the x86_64 half of the committed universal libraries is unsigned, and the default checks every half
    codesign --verify -a arm64 "$f" || die "$(basename "$f") has no valid signature (ad hoc is enough: codesign --force -s - <file>)"
  done
  echo "ok: $publish"
}

[ $# -gt 0 ] || set -- all
for step in "$@"; do
  case "$step" in
    all)
      check
      if has_metal; then shaders; else echo "no Xcode with a Metal compiler: the shaders are not checked"; fi
      natives; build; publish_client; verify; run_tests ;;
    check) check ;;
    natives) natives ;;
    shaders) shaders ;;
    build) build ;;
    test) run_tests ;;
    publish) publish_client ;;
    verify) verify ;;
    *) die "unknown step '$step' (check, shaders, natives, build, publish, verify, test, all)" ;;
  esac
done
