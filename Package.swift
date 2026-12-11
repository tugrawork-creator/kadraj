// swift-tools-version:5.10
import PackageDescription

let package = Package(
    name: "Kadraj",
    platforms: [.macOS("26.0")],
    targets: [
        .executableTarget(
            name: "Kadraj",
            path: "Sources/Kadraj",
            linkerSettings: [
                .linkedFramework("ScreenCaptureKit"),
                .linkedFramework("Carbon"),
            ]
        )
    ]
)
