#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
ROOT_DIR="$(cd "$SCRIPT_DIR/.." && pwd)"
DIST_DIR="$ROOT_DIR/dist"
APP_BUNDLE="$DIST_DIR/Pinpoint.app"
CONTENTS_DIR="$APP_BUNDLE/Contents"
MACOS_DIR="$CONTENTS_DIR/MacOS"
RESOURCES_DIR="$CONTENTS_DIR/Resources"

cd "$ROOT_DIR"

echo "[1/5] 生成应用图标 (AppIcon.icns)..."
if [[ ! -f "$ROOT_DIR/Resources/AppIcon.icns" ]]; then
    bash "$SCRIPT_DIR/generate-icon.sh" "$ROOT_DIR/Resources/AppIcon.icns"
fi

echo "[2/5] 编译 Release 版本..."
swift build -c release

BIN_PATH="$(swift build -c release --show-bin-path)/Pinpoint"
if [[ ! -f "$BIN_PATH" ]]; then
    echo "错误：未找到编译产物 $BIN_PATH" >&2
    exit 1
fi

echo "[3/5] 组装 Pinpoint.app..."
rm -rf "$APP_BUNDLE"
mkdir -p "$MACOS_DIR" "$RESOURCES_DIR"
cp -f "$BIN_PATH" "$MACOS_DIR/Pinpoint"
chmod 755 "$MACOS_DIR/Pinpoint"
strip -x "$MACOS_DIR/Pinpoint" || true
cp -f "$ROOT_DIR/Resources/Info.plist" "$CONTENTS_DIR/Info.plist"
cp -f "$ROOT_DIR/Resources/AppIcon.icns" "$RESOURCES_DIR/AppIcon.icns"
cp -R "$ROOT_DIR/Resources/zh-Hans.lproj" "$ROOT_DIR/Resources/en.lproj" "$RESOURCES_DIR/"

echo "[4/5] 代码签名并校验..."
SIGN_IDENTITY="${PINPOINT_SIGN_IDENTITY:-}"
if [[ -z "$SIGN_IDENTITY" ]]; then
    if security find-identity -v -p codesigning 2>/dev/null | grep -Fq '"MacStat Local Dev"'; then
        SIGN_IDENTITY="MacStat Local Dev"
    else
        SIGN_IDENTITY="-"
    fi
fi
codesign --force --deep --sign "$SIGN_IDENTITY" "$APP_BUNDLE"
codesign --verify --deep --strict "$APP_BUNDLE"

echo "[5/5] 生成发布压缩包..."
VERSION="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$CONTENTS_DIR/Info.plist")"
ZIP_PATH="$DIST_DIR/Pinpoint-$VERSION.zip"
rm -f "$ZIP_PATH"
ditto -c -k --norsrc --noextattr --keepParent "$APP_BUNDLE" "$ZIP_PATH"

echo ""
echo "打包完成：$APP_BUNDLE (identity: $SIGN_IDENTITY)"
du -sh "$APP_BUNDLE"
ls -lh "$MACOS_DIR/Pinpoint" "$ZIP_PATH"
