// swift-tools-version:5.9
// Penguin — Mac sürümü. Dış paket YOK; sadece AppKit.
// Derleme ve .app paketi için: ./mac/build.sh
import PackageDescription

let package = Package(
    name: "Penguin",
    platforms: [.macOS(.v13)],
    targets: [
        .executableTarget(
            name: "Penguin",
            path: "Sources/Penguin"
        )
    ]
)
