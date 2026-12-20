using Nib.Input;

namespace Nib;

public record PointSample(float X, float Y, float Pressure, bool Contact, bool Hover);

public record StatsSnapshot(
    string State, string Status, int Connections, HelloPacket? Hello, double RttMs,
    int SamplesPerSecond, double LatencyAvgMs, double LatencyP95Ms, int LatencySamples,
    PenPacket? LastPen, int Squeezes, int DoubleTaps, string LastButton, long TotalPen,
    bool PenInput, PixelRect? Screen, UnitRect? Area, long Injected, long InjectErrors, string LastInjectError, double InjectMicros,
    string Tool, bool Eyedropper, string LastShortcut, string ShortcutError, string Target);

/// <summary>Collects what arrives from the iPad for the live view and the test driver. Thread-safe.</summary>
public sealed class LinkStats
{
    readonly NibLink _link;
    readonly PenBridge _bridge;
    readonly Shortcuts _shortcuts;
    readonly object _lock = new();
    readonly Queue<double> _arrivals = new();
    readonly Queue<(double t, double age)> _latency = new();
    readonly PointSample[] _trail = new PointSample[900];
    int _trailCount, _trailHead;
    PenPacket? _last;
    int _squeezes, _taps;
    long _total;
    string _lastButton = "none";

    public LinkStats(NibLink link, PenBridge bridge, Shortcuts shortcuts)
    {
        _link = link;
        _bridge = bridge;
        _shortcuts = shortcuts;
        link.Pen += OnPen;
        link.Button += OnButton;
    }

    void OnPen(PenPacket p)
    {
        double now = NibLink.PcNow;
        double age = _link.AgeMs(p.Time);
        bool contact = p.Phase is PenPhase.Down or PenPhase.Move;
        lock (_lock)
        {
            _last = p;
            _total++;
            _arrivals.Enqueue(now);
            if (contact && !double.IsNaN(age)) _latency.Enqueue((now, age));
            Trim(now);
            if (p.Phase != PenPhase.HoverExit)
            {
                _trail[_trailHead] = new(p.X, p.Y, p.Pressure, contact, p.Phase == PenPhase.Hover);
                _trailHead = (_trailHead + 1) % _trail.Length;
                _trailCount = Math.Min(_trailCount + 1, _trail.Length);
            }
        }
    }

    void OnButton(ButtonPacket b)
    {
        lock (_lock)
        {
            string kind = b.Kind == ButtonPacket.Squeeze ? "squeeze" : "double-tap";
            string phase = b.Phase switch { 0 => "began", 1 => "changed", 2 => "ended", _ => "cancelled" };
            _lastButton = b.Kind == ButtonPacket.DoubleTap ? kind : $"{kind} {phase}";
            if (b.Phase == ButtonPacket.Ended) { if (b.Kind == ButtonPacket.Squeeze) _squeezes++; else _taps++; }
        }
    }

    void Trim(double now)
    {
        while (_arrivals.Count > 0 && _arrivals.Peek() < now - 1) _arrivals.Dequeue();
        while (_latency.Count > 0 && _latency.Peek().t < now - 2) _latency.Dequeue();
    }

    public StatsSnapshot Snapshot()
    {
        lock (_lock)
        {
            Trim(NibLink.PcNow);
            var ages = _latency.Select(x => x.age).OrderBy(x => x).ToArray();
            double avg = ages.Length > 0 ? ages.Average() : double.NaN;
            double p95 = ages.Length > 0 ? ages[Math.Min(ages.Length - 1, (int)(ages.Length * 0.95))] : double.NaN;
            return new(_link.State.ToString(), _link.StatusText, _link.Connections, _link.LastHello, _link.RttMs,
                _arrivals.Count, avg, p95, ages.Length, _last, _squeezes, _taps, _lastButton, _total,
                _bridge.Enabled, _bridge.Map?.Screen, _bridge.Map?.Area, _bridge.Injected, _bridge.Errors, _bridge.LastError, _bridge.InjectMicros,
                _shortcuts.Mode.ToString(), _shortcuts.EyedropperArmed, _shortcuts.LastAction, _shortcuts.LastError, _bridge.TargetName);
        }
    }

    /// <summary>Recent points, oldest first.</summary>
    public PointSample[] Trail()
    {
        lock (_lock)
        {
            var r = new PointSample[_trailCount];
            int start = (_trailHead - _trailCount + _trail.Length) % _trail.Length;
            for (int i = 0; i < _trailCount; i++) r[i] = _trail[(start + i) % _trail.Length];
            return r;
        }
    }
}
