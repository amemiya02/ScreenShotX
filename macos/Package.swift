// swift-tools-version: 6.0
import PackageDescription

let package = Package(
    name: "ScreenShotX",
    platforms: [.macOS(.v14)],
    targets: [
        // Platform-neutral logic: geometry, state machines, formats, models.
        // No AppKit here so that everything in it is unit-testable.
        .target(name: "ScreenShotXCore"),
        // The AppKit application. Built in Swift 5 language mode because
        // ScreenCaptureKit and Carbon are not yet annotated for strict
        // concurrency; the core library is strict.
        .executableTarget(
            name: "ScreenShotX",
            dependencies: ["ScreenShotXCore"],
            path: "Sources/ScreenShotXApp",
            swiftSettings: [.swiftLanguageMode(.v5)]
        ),
        .testTarget(name: "ScreenShotXCoreTests", dependencies: ["ScreenShotXCore"]),
    ]
)
