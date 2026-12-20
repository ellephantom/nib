using System.ComponentModel;
using static Nib.Input.Native;

namespace Nib.Input;

/// <summary>One pen sample. Pressure 0..1, tilt -90..90 degrees, rotation 0..359 degrees, screen pixels.</summary>
public record struct PenState(int X, int Y, bool InRange, bool InContact, float Pressure,
    int TiltX, int TiltY, int Rotation, bool Barrel = false, bool Eraser = false);

/// <summary>A synthetic Windows pen (Windows Ink). Apps see it exactly like a real pen.</summary>
public sealed class PenInjector : IDisposable
{
    readonly IntPtr _device;
    readonly POINTER_TYPE_INFO[] _buf = new POINTER_TYPE_INFO[1];
    bool _inRange, _inContact;
    PenState _last;

    /// <param name="windowsEffects">Whether Windows draws its pen feedback (cursor dot, tap ripples).</param>
    public PenInjector(bool windowsEffects = true)
    {
        _device = CreateSyntheticPointerDevice(PT_PEN, 1, windowsEffects ? POINTER_FEEDBACK_DEFAULT : POINTER_FEEDBACK_NONE);
        if (_device == IntPtr.Zero) throw new Win32Exception();
    }

    public void Send(PenState s)
    {
        if (!s.InRange)
        {
            if (!_inRange) return;
            if (_inContact) Inject(_last with { InContact = false }, POINTER_FLAG_INRANGE | POINTER_FLAG_UP);
            Inject(_last with { InContact = false }, POINTER_FLAG_UPDATE);
            _inRange = _inContact = false;
            return;
        }

        uint flags;
        if (s.InContact)
            flags = POINTER_FLAG_INRANGE | POINTER_FLAG_INCONTACT | POINTER_FLAG_FIRSTBUTTON
                    | (_inContact ? POINTER_FLAG_UPDATE : POINTER_FLAG_DOWN);
        else
            flags = POINTER_FLAG_INRANGE | (_inContact ? POINTER_FLAG_UP : POINTER_FLAG_UPDATE);

        Inject(s, flags);
        _inRange = true;
        _inContact = s.InContact;
        _last = s;
    }

    void Inject(PenState s, uint flags)
    {
        ref var p = ref _buf[0];
        p = default;
        p.type = PT_PEN;
        p.penInfo.pointerInfo.pointerType = PT_PEN;
        p.penInfo.pointerInfo.pointerFlags = flags;
        p.penInfo.pointerInfo.ptPixelLocation = new POINT { X = s.X, Y = s.Y };
        p.penInfo.penMask = PEN_MASK_PRESSURE | PEN_MASK_ROTATION | PEN_MASK_TILT_X | PEN_MASK_TILT_Y;
        p.penInfo.pressure = s.InContact ? (uint)Math.Clamp(MathF.Round(s.Pressure * 1024f), 1, 1024) : 0;
        p.penInfo.rotation = (uint)(((s.Rotation % 360) + 360) % 360);
        p.penInfo.tiltX = Math.Clamp(s.TiltX, -90, 90);
        p.penInfo.tiltY = Math.Clamp(s.TiltY, -90, 90);
        uint pf = 0;
        if (s.Barrel) pf |= PEN_FLAG_BARREL;
        if (s.Eraser) pf |= PEN_FLAG_INVERTED | (s.InContact ? PEN_FLAG_ERASER : 0);
        p.penInfo.penFlags = pf;
        if (!InjectSyntheticPointerInput(_device, _buf, 1)) throw new Win32Exception();
    }

    /// <summary>iPad altitude/azimuth (radians, azimuth = direction the cap points, y down) to Windows tilt.</summary>
    public static (int tiltX, int tiltY) TiltFromAltAz(double altitude, double azimuth)
    {
        double h = Math.Cos(altitude), z = Math.Max(Math.Sin(altitude), 1e-6);
        double tx = Math.Atan(h * Math.Cos(azimuth) / z) * 180 / Math.PI;
        double ty = Math.Atan(h * Math.Sin(azimuth) / z) * 180 / Math.PI;
        return ((int)Math.Round(tx), (int)Math.Round(ty));
    }

    public void Dispose()
    {
        try { Send(_last with { InRange = false }); } catch { }
        DestroySyntheticPointerDevice(_device);
    }
}
