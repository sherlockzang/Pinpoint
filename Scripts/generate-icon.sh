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
import Foundation

let iconsetPath = CommandLine.arguments[1]

let sizes: [(name: String, px: CGFloat)] = [
    ("icon_16x16.png", 16),
    ("icon_16x16@2x.png", 32),
    ("icon_32x32.png", 32),
    ("icon_32x32@2x.png", 64),
    ("icon_128x128.png", 128),
    ("icon_128x128@2x.png", 256),
    ("icon_256x256.png", 256),
    ("icon_256x256@2x.png", 512),
    ("icon_512x512.png", 512),
    ("icon_512x512@2x.png", 1024)
]

func drawIcon(px: CGFloat) -> Data? {
    guard let rep = NSBitmapImageRep(
        bitmapDataPlanes: nil,
        pixelsWide: Int(px),
        pixelsHigh: Int(px),
        bitsPerSample: 8,
        samplesPerPixel: 4,
        hasAlpha: true,
        isPlanar: false,
        colorSpaceName: .calibratedRGB,
        bytesPerRow: 0,
        bitsPerPixel: 0
    ) else { return nil }
    rep.size = NSSize(width: px, height: px)

    guard let ctx = NSGraphicsContext(bitmapImageRep: rep) else { return nil }
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = ctx
    let cg = ctx.cgContext

    let rect = CGRect(x: 0, y: 0, width: px, height: px)
    let inset = px * 0.097
    let bgRect = rect.insetBy(dx: inset, dy: inset)
    let radius = bgRect.width * 0.225
    let squirclePath = NSBezierPath(roundedRect: bgRect, xRadius: radius, yRadius: radius)

    // Soft ambient shadow
    if px >= 64 {
        NSGraphicsContext.saveGraphicsState()
        let shadow = NSShadow()
        shadow.shadowColor = NSColor.black.withAlphaComponent(0.36)
        shadow.shadowOffset = NSSize(width: 0, height: -px * 0.015)
        shadow.shadowBlurRadius = px * 0.032
        shadow.set()
        NSColor(srgbRed: 0.08, green: 0.09, blue: 0.13, alpha: 1.0).setFill()
        squirclePath.fill()
        NSGraphicsContext.restoreGraphicsState()
    }

    // Dark graphite gradient background
    NSGraphicsContext.saveGraphicsState()
    squirclePath.addClip()
    let bgGrad = NSGradient(colors: [
        NSColor(srgbRed: 0.16, green: 0.18, blue: 0.24, alpha: 1.0),
        NSColor(srgbRed: 0.07, green: 0.08, blue: 0.11, alpha: 1.0)
    ])!
    bgGrad.draw(in: squirclePath, angle: -90)

    // Precision crosshair grid ring (Pinpoint motif)
    let cx = px * 0.5
    let cy = px * 0.5
    let ringR = bgRect.width * 0.28
    let strokeW = max(1.0, px * 0.036)

    cg.setStrokeColor(NSColor.white.withAlphaComponent(0.92).cgColor)
    cg.setLineWidth(strokeW)
    cg.strokeEllipse(in: CGRect(x: cx - ringR, y: cy - ringR, width: ringR * 2, height: ringR * 2))

    // 4 reticle ticks
    let innerTick = ringR * 0.58
    let outerTick = ringR * 1.28
    cg.setLineCap(.round)
    let directions: [(CGFloat, CGFloat)] = [(1, 0), (-1, 0), (0, 1), (0, -1)]
    for (dx, dy) in directions {
        cg.move(to: CGPoint(x: cx + dx * innerTick, y: cy + dy * innerTick))
        cg.addLine(to: CGPoint(x: cx + dx * outerTick, y: cy + dy * outerTick))
        cg.strokePath()
    }

    // Vibrant vermilion center pinpoint badge
    let dotR = bgRect.width * 0.115
    cg.saveGState()
    if px >= 32 {
        cg.setShadow(
            offset: CGSize(width: 0, height: -px * 0.008),
            blur: px * 0.025,
            color: NSColor(srgbRed: 1.0, green: 0.23, blue: 0.19, alpha: 0.55).cgColor
        )
    }
    cg.setFillColor(NSColor(srgbRed: 1.0, green: 0.231, blue: 0.188, alpha: 1.0).cgColor)
    cg.fillEllipse(in: CGRect(x: cx - dotR, y: cy - dotR, width: dotR * 2, height: dotR * 2))
    cg.restoreGState()

    // Crisp subtle inner white ring around dot
    cg.setStrokeColor(NSColor.white.withAlphaComponent(0.92).cgColor)
    cg.setLineWidth(max(0.6, px * 0.014))
    cg.strokeEllipse(in: CGRect(x: cx - dotR, y: cy - dotR, width: dotR * 2, height: dotR * 2))

    NSGraphicsContext.restoreGraphicsState()

    // Hairline rim highlight
    NSColor.white.withAlphaComponent(0.14).setStroke()
    squirclePath.lineWidth = max(0.5, px * 0.003)
    squirclePath.stroke()

    NSGraphicsContext.restoreGraphicsState()
    return rep.representation(using: .png, properties: [:])
}

for item in sizes {
    if let data = drawIcon(px: item.px) {
        let url = URL(fileURLWithPath: iconsetPath).appendingPathComponent(item.name)
        try? data.write(to: url)
    }
}
EOF

mkdir -p "$(dirname "$OUTPUT_ICNS")"
iconutil -c icns "$ICONSET" -o "$OUTPUT_ICNS"
echo "已生成图标：$OUTPUT_ICNS"
