#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
ROOT_DIR="$(cd "$SCRIPT_DIR/.." && pwd)"
DIST_APP="$ROOT_DIR/dist/Pinpoint.app"
TARGET_APP="/Applications/Pinpoint.app"

if [[ ! -d "$DIST_APP" ]]; then
    echo "未找到 Release 构建产物，开始编译..."
    bash "$SCRIPT_DIR/build-release.sh"
fi

echo "正在关闭旧版 Pinpoint..."
if pgrep -x "Pinpoint" >/dev/null 2>&1; then
    pkill -TERM -x "Pinpoint" || true
    for _ in $(seq 1 20); do
        if ! pgrep -x "Pinpoint" >/dev/null 2>&1; then break; fi
        sleep 0.2
    done
fi

echo "正在安装至 $TARGET_APP..."
rm -rf "$TARGET_APP"
cp -R "$DIST_APP" "$TARGET_APP"
codesign --verify --deep --strict "$TARGET_APP"

echo "安装完成：$TARGET_APP"
if [[ "${1:-}" == "--no-launch" ]]; then
    echo "已跳过自动启动（--no-launch）。"
else
    echo "正在启动 Pinpoint..."
    open "$TARGET_APP"
fi
