#!/bin/sh
# Build and run the alh_image / alh_dedup native tests on Linux.
set -eu
cd "$(dirname "$0")"
CXX="${CXX:-g++}"
"$CXX" -O2 -std=c++17 -Wall -Wextra \
    -I../ios/Runner/Native \
    test_image_dedup.cpp \
    ../ios/Runner/Native/alh_image.cpp \
    ../ios/Runner/Native/alh_dedup.cpp \
    -o /tmp/test_image_dedup
/tmp/test_image_dedup
