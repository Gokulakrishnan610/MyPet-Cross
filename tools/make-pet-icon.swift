import AppKit
import SwiftUI

// Renders the foreground layer of the Android adaptive icon: the Ember cat inside the safe zone. Usage: make-pet-icon <output.png>
@main
@MainActor
struct MakePetIcon {
    static func main() throws {
        let view = ZStack { Pet(style: .ember).frame(width: 300, height: 300).offset(y: 6) }.frame(width: 432, height: 432)
        let renderer = ImageRenderer(content: view)
        renderer.scale = 1
        guard let image = renderer.cgImage, let data = NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:]) else { exit(1) }
        try data.write(to: URL(fileURLWithPath: CommandLine.arguments[1]))
    }
}
