import Foundation

// A tiny Mac host for interoperability tests. It uses the real MacCompanion from Mac NOVA.
// It prints "PORT <n>" and "CODE <pairing code>" and then serves until it is killed.
@main
@MainActor
enum MacHost {
    static func main() async throws {
        let bridge = MacCompanion()
        bridge.allowControl = CommandLine.arguments.contains("--allow-control")
        bridge.automate = { prompt, onText in
            onText("✓ Opened \(prompt)")
            try await Task.sleep(for: .milliseconds(300))
            onText("✓ Opened \(prompt)\n\nDone")
        }
        await bridge.start { prompt, onText in
            try await Task.sleep(for: .milliseconds(400))
            onText("Reply to " + prompt)
        }
        for _ in 0..<100 where bridge.pairingCode.isEmpty { try await Task.sleep(for: .milliseconds(100)) }
        guard let port = bridge.port, !bridge.pairingCode.isEmpty else { print("FAILED \(bridge.status)"); exit(1) }
        print("PORT \(port.rawValue)")
        print("CODE \(bridge.pairingCode)")
        fflush(stdout)
        while true { try await Task.sleep(for: .seconds(3600)) }
    }
}
