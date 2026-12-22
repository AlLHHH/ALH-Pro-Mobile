#!/usr/bin/env bash
# Rebuild librifewarp.so for all three Android ABIs (C CPU core + C++ ncnn::Layer with Vulkan).
#
# Usage (Git Bash):
#   cd /d/deep/alh-pro-mobile
#   ALHPRO_NDK=/d/android-sdk/ndk/29.0.14206865 bash ALHProMobile/Native/rife_warp/build-warp.sh
#
# Hard constraints (asserted at the end):
#   1) No libc++_shared.so / libatomic dependency.
#   2) NEEDED libncnn.so present; only system libs + libncnn.so.
#   3) Every strong undefined symbol is provided by libncnn.so or the NDK sysroot libs.
#   4) Exports rife_warp_register / run / set_threads / get_stats / reset_stats / build_tag.
#
# ncnn C++ headers are vendored under ncnn_include/ from Tencent/ncnn tag 20260526
# (BSD-3-Clause, matching libncnn.so 1.0.20260526). The prebuilt libncnn.so exports
# the C++ ncnn::Layer/Net/Pipeline/VkMat symbols required for a real Vulkan layer.
set -euo pipefail

NDK="${ALHPRO_NDK:-/d/android-sdk/ndk/29.0.14206865}"
HERE="$(cd "$(dirname "$0")" && pwd)"
ROOT="$(cd "$HERE/../.." && pwd)"          # ALHProMobile
NAT="$HERE"
INC="$HERE/ncnn_include"
LIBS="$ROOT/Platforms/Android/libs"
CC="$NDK/toolchains/llvm/prebuilt/windows-x86_64/bin/clang.exe"
CXX="$NDK/toolchains/llvm/prebuilt/windows-x86_64/bin/clang++.exe"
RE="$NDK/toolchains/llvm/prebuilt/windows-x86_64/bin/llvm-readelf.exe"
NM="$NDK/toolchains/llvm/prebuilt/windows-x86_64/bin/llvm-nm.exe"
MINAPI=24

[ -x "$CC" ]  || { echo "NDK clang not found: $CC (set ALHPRO_NDK)"; exit 1; }
[ -x "$CXX" ] || { echo "NDK clang++ not found: $CXX"; exit 1; }

if command -v python >/dev/null 2>&1; then PY=python; elif command -v python3 >/dev/null 2>&1; then PY=python3; else echo "python not found"; exit 1; fi
"$PY" "$NAT/gen_shader_header.py" || { echo "shader header generation failed"; exit 1; }

ABI_TRIPLE=(
  "arm64-v8a|aarch64-linux-android|aarch64-linux-android"
  "armeabi-v7a|armv7a-linux-androideabi|arm-linux-androideabi"
  "x86_64|x86_64-linux-android|x86_64-linux-android"
)

OBJ="$(mktemp -d)"
trap 'rm -rf "$OBJ"' EXIT

for entry in "${ABI_TRIPLE[@]}"; do
  abi="${entry%%|*}"; triple="$(echo "$entry" | cut -d'|' -f2)"; sysdir="$(echo "$entry" | cut -d'|' -f3)"
  out="$LIBS/$abi/librifewarp.so"
  [ -d "$(dirname "$out")" ] || { echo "skip $abi: missing $(dirname "$out")"; continue; }
  [ -f "$LIBS/$abi/libncnn.so" ] || { echo "skip $abi: missing libncnn.so"; continue; }

  "$CC" --target="${triple}${MINAPI}" -c -fPIC -O3 -std=c11 -Wall \
      -o "$OBJ/rife_warp_core.o" "$NAT/rife_warp_core.c"

  "$CXX" --target="${triple}${MINAPI}" -c -fPIC -O3 -std=c++17 -Wall \
      -fno-exceptions -fno-rtti \
      -I"$INC" -I"$NAT" \
      -o "$OBJ/rife_warp_layer.o" "$NAT/rife_warp_layer.cpp"

  "$CXX" --target="${triple}${MINAPI}" -shared -fPIC \
      "$OBJ/rife_warp_core.o" "$OBJ/rife_warp_layer.o" -o "$out" \
      -L"$LIBS/$abi" -lncnn -static-libstdc++ -lm -llog -ldl -Wl,--build-id=none

  echo "built $abi -> $out ($(stat -c%s "$out") bytes)"
done

bad=0
for entry in "${ABI_TRIPLE[@]}"; do
  abi="${entry%%|*}"; f="$LIBS/$abi/librifewarp.so"
  [ -f "$f" ] || continue
  echo "--- $abi exports ---"
  exports=$("$NM" -D --defined-only "$f" | awk '{print $NF}' | grep -E "^rife_" || true)
  echo "$exports"
  for need in rife_warp_register rife_warp_run rife_warp_set_threads rife_warp_get_stats rife_warp_reset_stats rife_warp_build_tag; do
    echo "$exports" | grep -qx "$need" || { echo "!! $abi missing export $need"; bad=1; }
  done
  tag=$("$NM" -D --defined-only "$f" >/dev/null; grep -a -o '2026-12-21a C-core+C++layer(vulkan warp fp16+fp32)' "$f" | head -n1 || true)
  [ -n "$tag" ] || { echo "!! $abi build tag not updated"; bad=1; }
done

for entry in "${ABI_TRIPLE[@]}"; do
  abi="${entry%%|*}"; sysdir="$(echo "$entry" | cut -d'|' -f3)"; f="$LIBS/$abi/librifewarp.so"
  [ -f "$f" ] || continue
  neededs=$("$RE" -d "$f" | grep -oE '\((NEEDED)\).*\[[^]]+\]' | sed -E 's/.*\[([^]]+)\]/\1/' | tr '\n' ' ')
  echo "--- $abi NEEDED: $neededs"
  case " $neededs" in *libc++_shared.so*) echo "!! $abi depends on libc++_shared.so"; bad=1;; esac
  case " $neededs" in *libatomic*) echo "!! $abi depends on libatomic"; bad=1;; esac
  case " $neededs" in *libncnn.so*) ;; *) echo "!! $abi missing NEEDED libncnn.so"; bad=1;; esac
  for n in $neededs; do
    case "$n" in
      libncnn.so|libc.so|libm.so|liblog.so|libdl.so|libandroid.so|libjnigraphics.so) ;;
      *) echo "!! $abi unexpected NEEDED $n"; bad=1;;
    esac
  done
  sysroot="$NDK/toolchains/llvm/prebuilt/windows-x86_64/sysroot/usr/lib/$sysdir/$MINAPI"
  providers=("$LIBS/$abi/libncnn.so" "$sysroot/libc.so" "$sysroot/libm.so" "$sysroot/liblog.so" "$sysroot/libdl.so" "$sysroot/libandroid.so" "$sysroot/libjnigraphics.so")
  prov="$OBJ/provided_$abi.txt"; und="$OBJ/undefined_$abi.txt"
  : > "$prov"
  for p in "${providers[@]}"; do
    [ -f "$p" ] || continue
    "$NM" -D --defined-only "$p" 2>/dev/null | awk '{print $NF}' | sed 's/@.*//' >> "$prov"
  done
  sort -u "$prov" -o "$prov"
  "$RE" --dyn-syms "$f" | awk '$7=="UND" && $5=="GLOBAL"{print $8}' | sed 's/@.*//' | sort -u > "$und"
  unres=$(comm -23 "$und" "$prov" | grep -v '^[[:space:]]*$' || true)
  if [ -n "$unres" ]; then
    echo "$unres" | sed "s/^/   !! $abi unresolved symbol: /"
    bad=1
  else
    echo "   $abi strong undefined symbols: $(wc -l < "$und"), all provided"
  fi
done

[ "$bad" = 0 ] || { echo "== assertions failed =="; exit 1; }
echo "== all three ABIs verified =="
