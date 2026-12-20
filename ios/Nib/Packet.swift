import Foundation

// Wire format, little-endian, one fixed-size packet per message (size set by the first byte).
// iPad -> PC
//   1 Pen    (40 B): u8 type, u8 phase, u16 flags, f64 time, f32 x, f32 y, f32 pressure, f32 altitude, f32 azimuth, f32 roll, f32 z
//            phase: 0 hover, 1 down, 2 move, 3 up, 4 cancel, 5 hover-exit. x,y 0..1 of the drawing area. pressure 0..1.
//            angles in radians (azimuth = direction the cap points, y down). z = hover height 0..1. flags bit0 = force is estimated.
//   2 Button (20 B): u8 type, u8 kind (1 squeeze, 2 double-tap), u8 phase (0 began, 1 changed, 2 ended, 3 cancelled), u8 0,
//            f32 x, f32 y (-1 if unknown), f64 time
//   3 Hello  (20 B): u8 type, u8 version, u16 0, f32 width pt, f32 height pt, f32 scale, f32 max fps
//   5 Pong   (24 B): u8 type, 7 x u8 0, f64 pc time (echoed), f64 ipad time
// PC -> iPad
//   4 Ping   (16 B): u8 type, 7 x u8 0, f64 pc time
//   6 Area   (20 B): u8 type, 3 x u8 0, f32 x, f32 y, f32 width, f32 height: the part of the surface (0..1) that maps to the screen
// Times are seconds on the iPad's uptime clock (the same clock as UITouch.timestamp).

enum PenPhase: UInt8 { case hover = 0, down = 1, move = 2, up = 3, cancel = 4, hoverExit = 5 }
enum ButtonKind: UInt8 { case squeeze = 1, doubleTap = 2 }

struct PacketWriter {
    var data = Data(capacity: 40)
    mutating func u8(_ v: UInt8) { data.append(v) }
    mutating func u16(_ v: UInt16) { withUnsafeBytes(of: v.littleEndian) { data.append(contentsOf: $0) } }
    mutating func f32(_ v: Float) { withUnsafeBytes(of: v.bitPattern.littleEndian) { data.append(contentsOf: $0) } }
    mutating func f64(_ v: Double) { withUnsafeBytes(of: v.bitPattern.littleEndian) { data.append(contentsOf: $0) } }
    mutating func zeros(_ n: Int) { data.append(contentsOf: [UInt8](repeating: 0, count: n)) }
}

enum Packet {
    static let protocolVersion: UInt8 = 1
    static let pingSize = 16
    static let areaSize = 20

    static func pen(_ phase: PenPhase, time: Double, x: Float, y: Float, pressure: Float,
                    altitude: Float, azimuth: Float, roll: Float, z: Float, estimated: Bool) -> Data {
        var w = PacketWriter()
        w.u8(1); w.u8(phase.rawValue); w.u16(estimated ? 1 : 0); w.f64(time)
        w.f32(x); w.f32(y); w.f32(pressure); w.f32(altitude); w.f32(azimuth); w.f32(roll); w.f32(z)
        return w.data
    }

    static func button(_ kind: ButtonKind, phase: UInt8, x: Float, y: Float, time: Double) -> Data {
        var w = PacketWriter()
        w.u8(2); w.u8(kind.rawValue); w.u8(phase); w.u8(0); w.f32(x); w.f32(y); w.f64(time)
        return w.data
    }

    static func hello(width: Float, height: Float, scale: Float, fps: Float) -> Data {
        var w = PacketWriter()
        w.u8(3); w.u8(protocolVersion); w.u16(0); w.f32(width); w.f32(height); w.f32(scale); w.f32(fps)
        return w.data
    }

    static func pong(pcTime: Double, ipadTime: Double) -> Data {
        var w = PacketWriter()
        w.u8(5); w.zeros(7); w.f64(pcTime); w.f64(ipadTime)
        return w.data
    }
}
