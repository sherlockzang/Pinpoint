#!/usr/bin/env bash
set -euo pipefail

OUTPUT_ICNS="${1:-Resources/AppIcon.icns}"
SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
ROOT_DIR="$(cd "$SCRIPT_DIR/.." && pwd)"
if [[ "$OUTPUT_ICNS" != /* ]]; then
    OUTPUT_ICNS="$ROOT_DIR/$OUTPUT_ICNS"
fi

TMP_DIR="$(mktemp -d)"
trap 'rm -rf "$TMP_DIR"' EXIT

ICONSET="$TMP_DIR/AppIcon.iconset"
mkdir -p "$ICONSET"

swift - "$ICONSET" <<'EOF'
import AppKit
import SwiftUI

// The same drawing as the menu bar glyph (Sources/Pinpoint/StatusGlyph.swift): a capture frame around a comment pin.
let iconsetPath = CommandLine.arguments[1]
let srgb = CGColorSpace(name: CGColorSpace.sRGB)!

func rgb(_ hex: Int, _ alpha: CGFloat = 1) -> CGColor {
    CGColor(srgbRed: CGFloat(hex >> 16 & 255) / 255, green: CGFloat(hex >> 8 & 255) / 255, blue: CGFloat(hex & 255) / 255, alpha: alpha)
}

func framePath(center: CGPoint, side: CGFloat, radius: CGFloat, arm: CGFloat) -> CGPath {
    let path = CGMutablePath()
    for (sx, sy) in [(-1, -1), (1, -1), (1, 1), (-1, 1)] as [(CGFloat, CGFloat)] {
        let corner = CGPoint(x: center.x + sx * side / 2, y: center.y + sy * side / 2)
        let end = CGPoint(x: corner.x, y: corner.y - sy * arm)
        path.move(to: CGPoint(x: corner.x - sx * arm, y: corner.y))
        path.addArc(tangent1End: corner, tangent2End: end, radius: radius)
        path.addLine(to: end)
    }
    return path
}

func pinPath(center: CGPoint, radius: CGFloat, tip: CGFloat) -> CGPath {
    let path = CGMutablePath()
    let bottom = CGPoint(x: center.x, y: center.y - radius)
    path.move(to: bottom)
    path.addArc(center: center, radius: radius, startAngle: -.pi / 2, endAngle: .pi, clockwise: false)
    path.addArc(tangent1End: CGPoint(x: center.x - radius, y: center.y - radius), tangent2End: bottom, radius: tip)
    path.closeSubpath()
    return path
}

func fillGradient(_ context: CGContext, _ path: CGPath, top: Int, bottom: Int) {
    context.saveGState()
    context.addPath(path)
    context.clip()
    let gradient = CGGradient(colorsSpace: srgb, colors: [rgb(top), rgb(bottom)] as CFArray, locations: [0, 1])!
    let box = path.boundingBox
    context.drawLinearGradient(gradient, start: CGPoint(x: 0, y: box.maxY), end: CGPoint(x: 0, y: box.minY), options: [])
    context.restoreGState()
}

func fillShadow(_ context: CGContext, _ path: CGPath, color: CGColor, unit: CGFloat, alpha: CGFloat) {
    context.saveGState()
    context.setShadow(offset: CGSize(width: 0, height: -10 * unit), blur: 25 * unit, color: rgb(0, alpha))
    context.addPath(path)
    context.setFillColor(color)
    context.fillPath()
    context.restoreGState()
}

func drawIcon(px: Int) -> Data {
    let context = CGContext(data: nil, width: px, height: px, bitsPerComponent: 8, bytesPerRow: 0, space: srgb, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    let unit = CGFloat(px) / 1024
    let center = CGPoint(x: 512 * unit, y: 512 * unit)

    // Small sizes use their own proportions, chosen so that edges land on whole pixels.
    let frame: (side: CGFloat, radius: CGFloat, arm: CGFloat, line: CGFloat)
    let pin: (radius: CGFloat, shift: CGFloat)
    let inset: CGFloat
    switch px {
    case ...16: frame = (576, 128, 176, 64); pin = (128, 0); inset = 64
    case ...32: frame = (512, 112, 160, 64); pin = (144, 16); inset = 96
    default: frame = (500, 104, 158, 50); pin = (134, 6); inset = 100
    }

    let body = Path(roundedRect: CGRect(x: 0, y: 0, width: 1024, height: 1024).insetBy(dx: inset, dy: inset).applying(.init(scaleX: unit, y: unit)), cornerRadius: 186 * unit, style: .continuous).cgPath
    if px >= 64 { fillShadow(context, body, color: rgb(0xE9261C), unit: unit, alpha: 0.3) }
    fillGradient(context, body, top: 0xFF6A4D, bottom: 0xE9261C)
    if px >= 128 {
        context.saveGState()
        context.addPath(body)
        context.clip()
        context.addPath(body)
        context.setStrokeColor(rgb(0xFFFFFF, 0.22))
        context.setLineWidth(5 * unit)
        context.strokePath()
        context.restoreGState()
    }

    context.addPath(framePath(center: center, side: frame.side * unit, radius: frame.radius * unit, arm: frame.arm * unit))
    context.setStrokeColor(rgb(0xFFFFFF, 0.95))
    context.setLineWidth(frame.line * unit)
    context.setLineCap(.round)
    context.strokePath()

    let pinCenter = CGPoint(x: center.x + pin.shift * unit, y: center.y + pin.shift * unit)
    let shape = pinPath(center: pinCenter, radius: pin.radius * unit, tip: 26 * unit)
    if px >= 64 { fillShadow(context, shape, color: rgb(0xFFECE8), unit: unit, alpha: 0.24) }
    fillGradient(context, shape, top: 0xFFFFFF, bottom: 0xFFECE8)
    if px >= 32 {
        let dot = (px == 32 ? 48 : 44) * unit
        context.setFillColor(rgb(0xEE3325))
        context.fillEllipse(in: CGRect(x: pinCenter.x - dot, y: pinCenter.y - dot, width: dot * 2, height: dot * 2))
    }
    return NSBitmapImageRep(cgImage: context.makeImage()!).representation(using: .png, properties: [:])!
}

for size in [16, 32, 128, 256, 512] {
    for scale in [1, 2] {
        let name = "icon_\(size)x\(size)\(scale == 2 ? "@2x" : "").png"
        try drawIcon(px: size * scale).write(to: URL(fileURLWithPath: iconsetPath).appendingPathComponent(name))
    }
}
EOF

mkdir -p "$(dirname "$OUTPUT_ICNS")"
iconutil -c icns "$ICONSET" -o "$OUTPUT_ICNS"
echo "已生成图标：$OUTPUT_ICNS"
