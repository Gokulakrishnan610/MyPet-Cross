import AppKit
import SwiftUI

// Renders Ember and Pip animation frames from Mac Rova's own pet drawing, so every platform shows the same pet.
// Usage: make-pet-sprites <output folder>
@main
@MainActor
struct MakePetSprites {
    static let size: CGFloat = 192

    static func png<V: View>(_ view: V) -> Data? {
        let renderer = ImageRenderer(content: view.frame(width: size, height: size))
        renderer.scale = 1
        guard let image = renderer.cgImage else { return nil }
        return NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:])
    }

    static func main() async throws {
        let folder = URL(fileURLWithPath: CommandLine.arguments[1])
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        for style in PetStyle.allCases {
            let name = style.rawValue.lowercased()
            func save(_ data: Data?, _ file: String) throws { if let data { try data.write(to: folder.appendingPathComponent("\(name)_\(file).png")) } }
            try save(png(Pet(style: style)), "idle")
            // Hop: the pet's reaction animation lasts 0.76 seconds.
            for i in 0..<10 {
                let t = Double(i) * 0.076
                try save(png(Pet(style: style, reactionStarted: Date().addingTimeInterval(-t))), "hop\(i)")
            }
            // Walking, wiggling and typing depend on the clock, so grab frames a few milliseconds apart.
            for i in 0..<8 {
                try save(png(Pet(style: style, walking: true)), "walk\(i)")
                try save(png(Pet(style: style, hovering: true)), "wiggle\(i)")
                try save(png(Pet(style: style, active: true, voiceWorkStarted: Date().addingTimeInterval(-1), voiceWorkInProgress: true)), "type\(i)")
                try await Task.sleep(for: .milliseconds(37))
            }
        }
    }
}
