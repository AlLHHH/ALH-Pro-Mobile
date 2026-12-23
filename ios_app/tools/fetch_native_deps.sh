#!/usr/bin/env bash
# Fetch pinned native dependencies for the iOS build:
#   ncnn 20261020 apple-vulkan xcframeworks (ncnn/glslang/openmp),
#   MoltenVK 1.4.2 iOS dynamic xcframework (Vulkan -> Metal for GPU mode).
# Only the iOS device + simulator slices are kept, pruned into
# ios/Frameworks/. The downloaded archives are verified by SHA-256.
# Usage: tools/fetch_native_deps.sh [--linux]
#   --linux also fetches the ncnn ubuntu-2404 shared build used by the
#   native_tests harness into native_tests/.ncnn-linux/.
set -euo pipefail
cd "$(dirname "$0")/.."
ROOT="$PWD"
CACHE="${ALH_DEPS_CACHE:-$ROOT/.deps-cache}"
mkdir -p "$CACHE" ios/Frameworks

fetch() { # url file sha256
  if [ ! -f "$CACHE/$2" ]; then
    echo "downloading $2"
    curl -fL -o "$CACHE/$2" "$1"
  fi
  echo "$3  $CACHE/$2" | sha256sum -c - >/dev/null || {
    echo "SHA-256 mismatch for $2" >&2; exit 1; }
}

fetch "https://github.com/Tencent/ncnn/releases/download/20261020/ncnn-20261020-apple-vulkan.zip" \
  ncnn-apple-vulkan.zip 90a0d963d352404942b92e079b830031e688bdf0f8065f61ca3502e75e9d0392
fetch "https://github.com/KhronosGroup/MoltenVK/releases/download/v1.4.2/MoltenVK-ios.tar" \
  MoltenVK-ios.tar b5d947b1660e6e9fed40b9cd2387e160aaab9e80b775c0cef7e14059405178c1

TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT
unzip -qo "$CACHE/ncnn-apple-vulkan.zip" -d "$TMP/ncnn"
tar -xf "$CACHE/MoltenVK-ios.tar" -C "$TMP"

python3 - "$TMP" "$ROOT/ios/Frameworks" <<'PY'
import plistlib, shutil, sys
from pathlib import Path
tmp, out = Path(sys.argv[1]), Path(sys.argv[2])
keep = {"ios-arm64", "ios-arm64_x86_64-simulator"}
for name in ("ncnn", "glslang", "openmp"):
    src = tmp / "ncnn" / f"{name}.xcframework"
    dst = out / f"{name}.xcframework"
    if dst.exists():
        shutil.rmtree(dst)
    dst.mkdir(parents=True)
    kept = []
    for slice_dir in sorted(src.iterdir()):
        if slice_dir.name in keep:
            shutil.copytree(slice_dir, dst / slice_dir.name, symlinks=True)
            kept.append(slice_dir.name)
    info = plistlib.loads((src / "Info.plist").read_bytes())
    info["AvailableLibraries"] = [
        lib for lib in info["AvailableLibraries"]
        if lib["LibraryIdentifier"] in kept
    ]
    (dst / "Info.plist").write_bytes(plistlib.dumps(info))
    print(name, "slices:", kept)
# MoltenVK iOS tar ships a device-only dynamic xcframework.
src = tmp / "MoltenVK" / "MoltenVK" / "dynamic" / "MoltenVK.xcframework"
dst = out / "MoltenVK.xcframework"
if dst.exists():
    shutil.rmtree(dst)
shutil.copytree(src, dst, symlinks=True)
print("MoltenVK slices:", sorted(p.name for p in dst.iterdir() if p.is_dir()))
PY

if [ "${1:-}" = "--linux" ]; then
  fetch "https://github.com/Tencent/ncnn/releases/download/20261020/ncnn-20261020-ubuntu-2404-shared.zip" \
    ncnn-ubuntu-2404-shared.zip 996e07a787550b782dd5891a2a60d7fa5d8f84452bb2f244ce0f3f9c01417842
  mkdir -p native_tests/.ncnn-linux
  unzip -qo "$CACHE/ncnn-ubuntu-2404-shared.zip" -d native_tests/.ncnn-linux
  echo "linux ncnn in native_tests/.ncnn-linux/"
fi
echo "done: $(du -sh ios/Frameworks | cut -f1) in ios/Frameworks"
