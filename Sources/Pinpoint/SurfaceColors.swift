import AppKit

/// Fill and outline of small surfaces (cards, chips) as plain layer colours.
/// System fill colours resolve to opaque black or white inside vibrant views, so these are explicit.
@MainActor
struct SurfaceColors {
    let fill: CGColor
    let border: CGColor

    init(for appearance: NSAppearance) {
        let isDark = appearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua
        fill = isDark ? CGColor(gray: 1, alpha: 0.07) : CGColor(gray: 0, alpha: 0.045)
        border = isDark ? CGColor(gray: 1, alpha: 0.13) : CGColor(gray: 0, alpha: 0.11)
    }
}
