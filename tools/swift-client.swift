import Foundation
import Network

// Uses Mac NOVA's own NovaLink client code (the same code the iPhone app uses) against another host.
// Usage: swift-client <port> <pairing code>
@main
enum SwiftClient {
    static func main() async throws {
        let port = NWEndpoint.Port(rawValue: UInt16(CommandLine.arguments[1])!)!
        guard let pairing = NovaLink.Pairing(code: CommandLine.arguments[2]) else { fatalError("bad code") }
        let endpoint = NWEndpoint.hostPort(host: "127.0.0.1", port: port)
        func call(_ op: NovaLink.Request.Operation, id: UUID? = nil, action: NovaLink.Action? = nil, prompt: String? = nil,
                  pairing: NovaLink.Pairing = pairing, token: Data? = nil) async throws -> NovaLink.Reply {
            try await NovaLink.exchange(.init(token: token ?? pairing.token, operation: op, id: id, action: action, prompt: prompt),
                                        endpoint: endpoint, pairing: pairing)
        }
        let id = UUID()
        let started = try await call(.submit, id: id, action: .chat, prompt: "hello from swift")
        precondition(started.jobs.count == 1, "job not created")
        var last = started
        for _ in 0..<40 where last.jobs.first?.state != .complete {
            try await Task.sleep(for: .milliseconds(150))
            last = try await call(.status)
        }
        precondition(last.jobs.first?.state == .complete, "chat did not finish")
        precondition(last.jobs.first?.result == "Reply to hello from swift", "wrong result: \(last.jobs.first?.result ?? "")")
        let denied = try await call(.submit, id: UUID(), action: .automate, prompt: "Notes")
        precondition(denied.error != nil, "automate should be gated")
        let removed = try await call(.removeJob, id: id)
        precondition(removed.jobs.isEmpty, "remove failed")
        let wrong = NovaLink.Pairing(fingerprint: Data(repeating: 1, count: 32), token: pairing.token)
        let rejected = try? await call(.status, pairing: wrong)
        precondition(rejected == nil, "wrong pin accepted")
        print("OK: Swift client (iPhone code) works with the C# host over TLS 1.3")
    }
}
