#!/usr/bin/env bash
# Build + run the ncnn core test on Linux against the official ncnn
# 20261020 ubuntu shared build. Override NCNN_DIR if it lives elsewhere.
set -euo pipefail
cd "$(dirname "$0")"
NCNN_DIR="${NCNN_DIR:-../../.ncnn/ncnn-20261020-ubuntu-2404-shared}"
MODELS_DIR="${MODELS_DIR:-../models}"
OUT="${TMPDIR:-/tmp}/alh_test_ncnn"
g++ -O2 -std=c++17 -Wall \
    -I "$NCNN_DIR/include" \
    -I ../ios/Runner/Native \
    test_ncnn.cpp ../ios/Runner/Native/alh_ncnn.cpp \
    -L "$NCNN_DIR/lib" -lncnn \
    -Wl,-rpath,"$(cd "$NCNN_DIR/lib" && pwd)" \
    -lpthread -o "$OUT"
"$OUT" "$MODELS_DIR"
