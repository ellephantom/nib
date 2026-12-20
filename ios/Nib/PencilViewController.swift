import UIKit

struct PenSample {
    var phase: PenPhase
    var x: Float, y: Float, pressure: Float
    var altitude: Float, azimuth: Float, roll: Float, z: Float
}

/// Full-screen black surface. Only Apple Pencil touches are used; fingers (and a resting palm) are ignored.
final class PencilView: UIView {
    var onSample: ((PenSample, Double, Bool) -> Void)?

    override init(frame: CGRect) {
        super.init(frame: frame)
        backgroundColor = .black
        isMultipleTouchEnabled = true
    }
    required init?(coder: NSCoder) { fatalError() }

    override func touchesBegan(_ touches: Set<UITouch>, with event: UIEvent?) { handle(touches, event, .down) }
    override func touchesMoved(_ touches: Set<UITouch>, with event: UIEvent?) { handle(touches, event, .move) }
    override func touchesEnded(_ touches: Set<UITouch>, with event: UIEvent?) { handle(touches, event, .up) }
    override func touchesCancelled(_ touches: Set<UITouch>, with event: UIEvent?) { handle(touches, event, .cancel) }

    private func handle(_ touches: Set<UITouch>, _ event: UIEvent?, _ phase: PenPhase) {
        let w = max(bounds.width, 1), h = max(bounds.height, 1)
        for touch in touches where touch.type == .pencil {
            let all = event?.coalescedTouches(for: touch) ?? [touch]
            for (i, t) in all.enumerated() {
                let last = i == all.count - 1
                let p: PenPhase
                switch phase {
                case .down: p = i == 0 ? .down : .move
                case .up: p = last ? .up : .move
                case .cancel:
                    if !last { continue }
                    p = .cancel
                default: p = .move
                }
                let loc = t.location(in: self)
                let pressure: Float = (p == .up || p == .cancel) ? 0
                    : Float(t.maximumPossibleForce > 0 ? min(t.force / t.maximumPossibleForce, 1) : 1)
                let s = PenSample(phase: p, x: Float(loc.x / w), y: Float(loc.y / h), pressure: pressure,
                                  altitude: Float(t.altitudeAngle), azimuth: Float(t.azimuthAngle(in: self)),
                                  roll: Float(t.rollAngle), z: 0)
                onSample?(s, t.timestamp, t.estimatedProperties.contains(.force))
            }
        }
    }
}

final class PencilViewController: UIViewController, UIPencilInteractionDelegate {
    private let pencilView = PencilView()
    private let readout = UILabel()
    private let dot = UIView()
    private lazy var feedback = UICanvasFeedbackGenerator(view: pencilView)
    private var displayLink: CADisplayLink?

    private var debugOn = UserDefaults.standard.object(forKey: "debugReadout") as? Bool ?? true
    private var linkStatus = "starting"
    private var last = PenSample(phase: .hoverExit, x: 0, y: 0, pressure: 0, altitude: 0, azimuth: 0, roll: 0, z: 0)
    private var samplesThisSecond = 0, samplesPerSecond = 0
    private var secondStart = CACurrentMediaTime()
    private var squeezes = 0, taps = 0, lastButton = "none"

    override func loadView() { view = pencilView }

    override var prefersStatusBarHidden: Bool { true }
    override var prefersHomeIndicatorAutoHidden: Bool { true }
    override var preferredScreenEdgesDeferringSystemGestures: UIRectEdge { .all }

    override func viewDidLoad() {
        super.viewDidLoad()

        pencilView.onSample = { [weak self] s, time, estimated in
            Link.shared.send(Packet.pen(s.phase, time: time, x: s.x, y: s.y, pressure: s.pressure,
                                        altitude: s.altitude, azimuth: s.azimuth, roll: s.roll, z: s.z, estimated: estimated))
            self?.note(s)
        }
        Link.shared.onStatus = { [weak self] in self?.linkStatus = $0 }

        let hover = UIHoverGestureRecognizer(target: self, action: #selector(hovered(_:)))
        pencilView.addGestureRecognizer(hover)

        let pencil = UIPencilInteraction()
        pencil.delegate = self
        pencilView.addInteraction(pencil)

        let threeFingers = UITapGestureRecognizer(target: self, action: #selector(toggleDebug))
        threeFingers.numberOfTouchesRequired = 3
        threeFingers.allowedTouchTypes = [NSNumber(value: UITouch.TouchType.direct.rawValue)]
        threeFingers.cancelsTouchesInView = false
        pencilView.addGestureRecognizer(threeFingers)

        readout.numberOfLines = 0
        readout.font = .monospacedSystemFont(ofSize: 13, weight: .regular)
        readout.textColor = UIColor(white: 1, alpha: 0.55)
        readout.isUserInteractionEnabled = false
        pencilView.addSubview(readout)

        dot.frame = CGRect(x: 0, y: 0, width: 14, height: 14)
        dot.layer.cornerRadius = 7
        dot.layer.borderWidth = 1.5
        dot.layer.borderColor = UIColor(red: 0.45, green: 0.8, blue: 1, alpha: 1).cgColor
        dot.isUserInteractionEnabled = false
        dot.isHidden = true
        pencilView.addSubview(dot)

        let link = CADisplayLink(target: self, selector: #selector(tick))
        link.preferredFrameRateRange = CAFrameRateRange(minimum: 8, maximum: 15, preferred: 12)
        link.add(to: .main, forMode: .common)
        displayLink = link
        applyDebug()
    }

    override func viewDidLayoutSubviews() {
        super.viewDidLayoutSubviews()
        let b = pencilView.bounds
        readout.frame = CGRect(x: 24, y: 20, width: b.width - 48, height: 140)
        let screen = view.window?.windowScene?.screen
        Link.shared.setHello(Packet.hello(width: Float(b.width), height: Float(b.height),
                                          scale: Float(screen?.scale ?? 2), fps: Float(screen?.maximumFramesPerSecond ?? 60)))
    }

    // MARK: hover (Pencil held just above the screen)

    @objc private func hovered(_ g: UIHoverGestureRecognizer) {
        let now = ProcessInfo.processInfo.systemUptime
        let b = pencilView.bounds
        switch g.state {
        case .began, .changed:
            let loc = g.location(in: pencilView)
            let s = PenSample(phase: .hover, x: Float(loc.x / max(b.width, 1)), y: Float(loc.y / max(b.height, 1)), pressure: 0,
                              altitude: Float(g.altitudeAngle), azimuth: Float(g.azimuthAngle(in: pencilView)),
                              roll: Float(g.rollAngle), z: Float(g.zOffset))
            Link.shared.send(Packet.pen(.hover, time: now, x: s.x, y: s.y, pressure: 0, altitude: s.altitude,
                                        azimuth: s.azimuth, roll: s.roll, z: s.z, estimated: false))
            note(s)
        case .ended, .cancelled:
            Link.shared.send(Packet.pen(.hoverExit, time: now, x: last.x, y: last.y, pressure: 0, altitude: last.altitude,
                                        azimuth: last.azimuth, roll: last.roll, z: 1, estimated: false))
            if last.phase == .hover { last.phase = .hoverExit }
        default:
            break
        }
    }

    // MARK: squeeze and double-tap (Apple Pencil Pro)

    func pencilInteraction(_ interaction: UIPencilInteraction, didReceiveTap tap: UIPencilInteraction.Tap) {
        let loc = tap.hoverPose?.location
        sendButton(.doubleTap, phase: 2, at: loc)
        taps += 1
        lastButton = "double-tap"
        haptic(at: loc)
    }

    func pencilInteraction(_ interaction: UIPencilInteraction, didReceiveSqueeze squeeze: UIPencilInteraction.Squeeze) {
        let loc = squeeze.hoverPose?.location
        let phase: UInt8
        switch squeeze.phase {
        case .began: phase = 0
        case .changed: phase = 1
        case .ended: phase = 2
        default: phase = 3
        }
        sendButton(.squeeze, phase: phase, at: loc)
        if phase == 2 {
            squeezes += 1
            haptic(at: loc)
        }
        lastButton = "squeeze " + ["began", "changed", "ended", "cancelled"][Int(phase)]
    }

    private func sendButton(_ kind: ButtonKind, phase: UInt8, at loc: CGPoint?) {
        let b = pencilView.bounds
        let x = loc.map { Float($0.x / max(b.width, 1)) } ?? -1
        let y = loc.map { Float($0.y / max(b.height, 1)) } ?? -1
        Link.shared.send(Packet.button(kind, phase: phase, x: x, y: y, time: ProcessInfo.processInfo.systemUptime))
    }

    private func haptic(at loc: CGPoint?) {
        feedback.alignmentOccurred(at: loc ?? CGPoint(x: pencilView.bounds.midX, y: pencilView.bounds.midY))
    }

    // MARK: debug readout (three-finger tap shows/hides it)

    private func note(_ s: PenSample) {
        last = s
        samplesThisSecond += 1
    }

    @objc private func toggleDebug() {
        debugOn.toggle()
        UserDefaults.standard.set(debugOn, forKey: "debugReadout")
        applyDebug()
    }

    private func applyDebug() {
        readout.isHidden = !debugOn
        if !debugOn { dot.isHidden = true }
        tick()
    }

    @objc private func tick() {
        let now = CACurrentMediaTime()
        if now - secondStart >= 1 {
            samplesPerSecond = Int(Double(samplesThisSecond) / (now - secondStart))
            samplesThisSecond = 0
            secondStart = now
        }
        guard debugOn else { return }
        let deg: (Float) -> Int = { Int(($0 * 180 / .pi).rounded()) }
        let state: String
        switch last.phase {
        case .down, .move: state = "touching"
        case .hover: state = "hovering"
        default: state = "away"
        }
        readout.text = """
            Nib \(Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "")   link: \(linkStatus)   port \(Link.port)
            pencil: \(state)   x \(String(format: "%.3f", last.x))  y \(String(format: "%.3f", last.y))   pressure \(String(format: "%.2f", last.pressure))   hover height \(String(format: "%.2f", last.z))
            altitude \(deg(last.altitude))\u{00B0}   azimuth \(deg(last.azimuth))\u{00B0}   barrel roll \(deg(last.roll))\u{00B0}
            samples/s \(samplesPerSecond)   squeezes \(squeezes)   double-taps \(taps)   last button: \(lastButton)
            three-finger tap hides this
            """
        let b = pencilView.bounds
        let visible = last.phase == .down || last.phase == .move || last.phase == .hover
        dot.isHidden = !visible
        if visible {
            let size: CGFloat = last.phase == .hover ? 14 : 6 + CGFloat(last.pressure) * 26
            dot.bounds = CGRect(x: 0, y: 0, width: size, height: size)
            dot.layer.cornerRadius = size / 2
            dot.backgroundColor = last.phase == .hover ? .clear : UIColor(red: 0.45, green: 0.8, blue: 1, alpha: 0.8)
            dot.center = CGPoint(x: CGFloat(last.x) * b.width, y: CGFloat(last.y) * b.height)
        }
    }
}
