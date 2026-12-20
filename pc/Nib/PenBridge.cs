using Microsoft.Win32;
using Nib.Input;
using LinkState = Nib.Input.LinkState;

namespace Nib;

/// <summary>
/// Turns Pencil samples from the iPad into a real Windows pen on the main monitor.
/// Runs on the link's receive thread, so each sample is injected the moment it arrives.
/// </summary>
public sealed class PenBridge : IDisposable
{
    readonly NibLink _link;
    readonly PenInjector _pen;
    readonly object _lock = new();
    readonly System.Threading.Timer _watchdog;
    ScreenMap? _map;
    PixelRect _screen;
    bool _enabled, _inRange, _inContact, _testFeed;
    double _lastSample;
    long _injected, _errors;
    double _injectTicks;
    string _lastError = "";

    /// <summary>How long without samples before the pen counts as gone (if the iPad never says the Pencil left).</summary>
    const double RangeTimeout = 0.5;

    public PenBridge(NibLink link, bool enabled)
    {
        _link = link;
        _enabled = enabled;
        _pen = new PenInjector();   // created on the UI thread; injection works from any thread
        _screen = PrimaryScreen();
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        link.Hello += _ => Remap();
        link.Pen += p => { if (!_testFeed) Handle(p); };
        link.StateChanged += (s, _) => { if (s != LinkState.Connected) LeaveRange(); };
        _watchdog = new System.Threading.Timer(_ => CheckRange(), null, 100, 100);
        Remap();
    }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            lock (_lock)
            {
                if (!value) LeaveRangeLocked();
                _enabled = value;
            }
        }
    }

    public ScreenMap? Map => _map;
    public bool InContact { get { lock (_lock) return _inContact; } }
    public long Injected => Interlocked.Read(ref _injected);
    public long Errors => Interlocked.Read(ref _errors);
    public string LastError => _lastError;
    /// <summary>Average time one injection call takes, in microseconds.</summary>
    public double InjectMicros { get { lock (_lock) return _injected > 0 ? _injectTicks / _injected * 1e6 : double.NaN; } }

    static PixelRect PrimaryScreen()
    {
        var b = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;   // physical pixels (the app is per-monitor DPI aware)
        return new PixelRect(b.X, b.Y, b.Width, b.Height);
    }

    void OnDisplayChanged(object? sender, EventArgs e)
    {
        _screen = PrimaryScreen();
        Remap();
    }

    /// <summary>Works out the mapping again (new iPad surface or new screen size) and shows it on the iPad.</summary>
    public void Remap(HelloPacket? surface = null)
    {
        var h = surface ?? _link.LastHello;
        if (h is not { Width: > 0, Height: > 0 } hello) return;
        var map = new ScreenMap(hello.Width, hello.Height, _screen);
        _map = map;
        _link.SendArea(map.Area);
    }

    public static PenState ToPenState(PenPacket p, ScreenMap map)
    {
        var (x, y) = map.ToScreen(p.X, p.Y);
        var (tx, ty) = PenInjector.TiltFromAltAz(p.Altitude, p.Azimuth);
        // iOS measures barrel roll the opposite way round to Windows (checked by twisting a rotation brush in Moko)
        int rot = (int)Math.Round(-p.Roll * 180 / Math.PI);
        bool contact = p.Phase is PenPhase.Down or PenPhase.Move;
        bool inRange = p.Phase is PenPhase.Hover or PenPhase.Down or PenPhase.Move or PenPhase.Up;
        return new PenState(x, y, inRange, contact, contact ? p.Pressure : 0, tx, ty, rot);
    }

    public void Handle(PenPacket p)
    {
        lock (_lock)
        {
            if (!_enabled || _map is not { } map) return;
            // Hover messages can arrive late, mid-stroke (iOS ends hover when the tip touches). Only Up/Cancel end a stroke.
            if (_inContact && p.Phase is PenPhase.Hover or PenPhase.HoverExit) return;
            var s = ToPenState(p, map);
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                _pen.Send(s);
                _injected++;
                _injectTicks += (System.Diagnostics.Stopwatch.GetTimestamp() - t0) / (double)System.Diagnostics.Stopwatch.Frequency;
            }
            catch (Exception e)
            {
                _errors++;
                _lastError = e.Message;
            }
            bool ended = _inContact && !s.InContact;
            _inRange = s.InRange;
            _inContact = s.InContact;
            _lastSample = NibLink.PcNow;
            if (ended) StrokeEnded?.Invoke();
        }
    }

    /// <summary>The Pencil tip just left the glass (after the lift reached Windows). Raised on the injecting thread: keep it quick.</summary>
    public event Action? StrokeEnded;

    void CheckRange()
    {
        lock (_lock)
            if (_inRange && NibLink.PcNow - _lastSample > RangeTimeout) LeaveRangeLocked();
    }

    void LeaveRange() { lock (_lock) LeaveRangeLocked(); }

    void LeaveRangeLocked()
    {
        if (!_inRange) return;
        try { _pen.Send(default); } catch { }
        bool ended = _inContact;
        _inRange = _inContact = false;
        if (ended) StrokeEnded?.Invoke();
    }

    /// <summary>For the end-to-end test: feed made-up samples as if they came from the iPad, with real ones ignored.</summary>
    public IDisposable BeginTestFeed(HelloPacket surface)
    {
        var before = (_enabled, _map);
        LeaveRange();
        _testFeed = true;
        _enabled = true;
        Remap(surface);
        return new Restore(() =>
        {
            LeaveRange();
            _testFeed = false;
            _enabled = before._enabled;
            _map = before._map;
            Remap();
        });
    }

    sealed class Restore(Action a) : IDisposable { public void Dispose() => a(); }

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        _watchdog.Dispose();
        lock (_lock) _pen.Dispose();
    }
}
