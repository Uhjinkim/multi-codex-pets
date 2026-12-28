// swift-tools-version: 5.8

import PackageDescription

let package = Package(
  name: "MultiCodexPets",
  defaultLocalization: "en",
  platforms: [
    .macOS(.v13)
  ],
  products: [
    .executable(name: "MultiCodexPets", targets: ["MultiCodexPets"]),
    .library(name: "MultiCodexPetsCore", targets: ["MultiCodexPetsCore"]),
  ],
  targets: [
    .target(name: "MultiCodexPetsCore", path: "macos/Sources/MultiCodexPetsCore"),
    .executableTarget(
      name: "MultiCodexPets",
      dependencies: ["MultiCodexPetsCore"],
      path: "macos/Sources/MultiCodexPets",
      resources: [.process("Resources")]
    ),
    .testTarget(
      name: "MultiCodexPetsCoreTests",
      dependencies: ["MultiCodexPetsCore"],
      path: "macos/Tests/MultiCodexPetsCoreTests"
    ),
    .testTarget(
      name: "MultiCodexPetsTests",
      dependencies: ["MultiCodexPets"],
      path: "macos/Tests/MultiCodexPetsTests"
    ),
  ]
)
