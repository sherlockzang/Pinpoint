// swift-tools-version: 6.0
import PackageDescription

let package = Package(
    name: "Pinpoint",
    platforms: [
        .macOS(.v15)
    ],
    products: [
        .library(name: "PinpointCore", targets: ["PinpointCore"]),
        .executable(name: "Pinpoint", targets: ["Pinpoint"])
    ],
    targets: [
        .target(
            name: "PinpointCore",
            path: "Sources/PinpointCore",
            linkerSettings: [
                .linkedFramework("Foundation"),
                .linkedFramework("CoreGraphics"),
                .linkedFramework("CoreText"),
                .linkedFramework("ImageIO"),
                .linkedFramework("UniformTypeIdentifiers"),
                .linkedFramework("Vision"),
                .linkedFramework("ScreenCaptureKit")
            ]
        ),
        .executableTarget(
            name: "Pinpoint",
            dependencies: ["PinpointCore"],
            path: "Sources/Pinpoint",
            linkerSettings: [
                .linkedFramework("AppKit"),
                .linkedFramework("CoreGraphics"),
                .linkedFramework("QuartzCore"),
                .linkedFramework("Carbon"),
                .linkedFramework("ServiceManagement"),
                .linkedFramework("ScreenCaptureKit"),
                .linkedFramework("Vision")
            ]
        ),
        .testTarget(
            name: "PinpointTests",
            dependencies: ["PinpointCore"],
            path: "Tests/PinpointTests"
        )
    ]
)
