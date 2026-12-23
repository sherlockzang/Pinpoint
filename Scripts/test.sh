#!/usr/bin/env bash
# 运行全部测试。装有完整 Xcode 时直接用 swift test；
# 只有命令行工具时，swift test 找不到 Testing 框架，需要手动加载宏插件和运行库。
set -euo pipefail

cd "$(cd "$(dirname "$0")" && pwd)/.."

DEVELOPER_DIR_PATH="$(xcode-select -p)"
if [[ "$DEVELOPER_DIR_PATH" != */CommandLineTools ]]; then
    exec swift test
fi

swift build --build-tests \
    -Xswiftc -load-plugin-library \
    -Xswiftc "$DEVELOPER_DIR_PATH/usr/lib/swift/host/plugins/testing/libTestingMacros.dylib"

DYLD_FRAMEWORK_PATH="$DEVELOPER_DIR_PATH/Library/Developer/Frameworks" \
DYLD_LIBRARY_PATH="$DEVELOPER_DIR_PATH/Library/Developer/usr/lib" \
    "$DEVELOPER_DIR_PATH/usr/libexec/swift/pm/swiftpm-testing-helper" \
    --test-bundle-path "$(swift build --show-bin-path)/PinpointTests.xctest/Contents/MacOS/PinpointTests" \
    --testing-library swift-testing
