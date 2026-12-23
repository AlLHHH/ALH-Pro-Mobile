#!/bin/sh
# 编译并运行 alh_frame.cpp（ALH Frame iOS 重写内核）合成帧测试。
set -e
cd "$(dirname "$0")"
NATIVE_DIR="../ios/Runner/Native"
g++ -O2 -std=c++17 -pthread -Wall -Wextra \
    -I"$NATIVE_DIR" \
    test_alh_frame.cpp "$NATIVE_DIR/alh_frame.cpp" \
    -o /tmp/test_alh_frame
/tmp/test_alh_frame
