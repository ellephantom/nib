import Foundation
import Network
import CoreGraphics

/// TCP server on the iPad. Over USB the PC reaches it through Apple's usbmuxd, which arrives on the loopback interface,
/// so we only listen there (no Local Network permission prompt). One PC at a time; a new connection replaces the old one.
final class Link {
    static let shared = Link()
    static let port: UInt16 = 47800

    private let queue = DispatchQueue(label: "nib.link", qos: .userInteractive)
    private var listener: NWListener?
    private var conn: NWConnection?
    private var hello = Data()
    private var inbox = Data()

    /// Called on the main thread with a short status text.
    var onStatus: ((String) -> Void)?
    /// Called on the main thread with the part of the surface (0..1) that the PC maps to its screen.
    var onArea: ((CGRect) -> Void)?

    private func setStatus(_ s: String) { DispatchQueue.main.async { self.onStatus?(s) } }

    func start() {
        queue.async { [self] in
            guard listener == nil else { return }
            let tcp = NWProtocolTCP.Options()
            tcp.noDelay = true
            let params = NWParameters(tls: nil, tcp: tcp)
            params.requiredInterfaceType = .loopback
            params.allowLocalEndpointReuse = true
            params.serviceClass = .interactiveVideo
            do {
                let l = try NWListener(using: params, on: NWEndpoint.Port(rawValue: Link.port)!)
                l.newConnectionHandler = { [weak self] c in self?.accept(c) }
                l.stateUpdateHandler = { [weak self] state in
                    guard let self else { return }
                    switch state {
                    case .ready:
                        if self.conn == nil { self.setStatus("waiting for PC") }
                    case .failed(let error):
                        self.setStatus("listener failed: \(error)")
                        self.listener?.cancel()
                        self.listener = nil
                        self.queue.asyncAfter(deadline: .now() + 1) { self.start() }
                    default:
                        break
                    }
                }
                l.start(queue: queue)
                listener = l
            } catch {
                setStatus("listener error: \(error)")
                queue.asyncAfter(deadline: .now() + 1) { self.start() }
            }
        }
    }

    func setHello(_ data: Data) {
        queue.async { self.hello = data }
    }

    func send(_ data: Data) {
        queue.async {
            self.conn?.send(content: data, completion: .idempotent)
        }
    }

    private func accept(_ c: NWConnection) {
        conn?.cancel()
        conn = c
        inbox.removeAll()
        c.stateUpdateHandler = { [weak self, weak c] state in
            guard let self, let c else { return }
            switch state {
            case .ready:
                self.setStatus("connected")
                if !self.hello.isEmpty { c.send(content: self.hello, completion: .idempotent) }
                self.receive(c)
            case .failed, .cancelled:
                if self.conn === c {
                    self.conn = nil
                    self.setStatus("waiting for PC")
                }
            default:
                break
            }
        }
        c.start(queue: queue)
    }

    private func receive(_ c: NWConnection) {
        c.receive(minimumIncompleteLength: 1, maximumLength: 4096) { [weak self] data, _, done, error in
            guard let self else { return }
            if let data, !data.isEmpty, self.conn === c { self.handle(data, c) }
            if done || error != nil { c.cancel(); return }
            self.receive(c)
        }
    }

    private func handle(_ data: Data, _ c: NWConnection) {
        inbox.append(data)
        while let type = inbox.first {
            let size: Int
            switch type {
            case 4: size = Packet.pingSize
            case 6: size = Packet.areaSize
            default: inbox.removeAll(); return   // unknown: drop what we have
            }
            guard inbox.count >= size else { return }
            let packet = Data(inbox.prefix(size))
            inbox = Data(inbox.dropFirst(size))
            if type == 4 {
                let bits = packet.withUnsafeBytes { $0.loadUnaligned(fromByteOffset: 8, as: UInt64.self) }
                let pcTime = Double(bitPattern: UInt64(littleEndian: bits))
                c.send(content: Packet.pong(pcTime: pcTime, ipadTime: ProcessInfo.processInfo.systemUptime), completion: .idempotent)
            } else {
                let f: (Int) -> CGFloat = { at in
                    let bits = packet.withUnsafeBytes { $0.loadUnaligned(fromByteOffset: at, as: UInt32.self) }
                    return CGFloat(Float(bitPattern: UInt32(littleEndian: bits)))
                }
                let area = CGRect(x: f(4), y: f(8), width: f(12), height: f(16))
                DispatchQueue.main.async { self.onArea?(area) }
            }
        }
    }
}
