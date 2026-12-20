using Microsoft.Win32;
using Nib.Input;
using LinkState = Nib.Input.LinkState;

namespace Nib;

/// <summary>
/// Turns Pencil samples from the iPad into a real Windows pen on the chosen monitor or region, with the pressure curve
/// from settings. Runs on the link's receive thread, so each sample is injected the moment it arrives.
/// </summary>
public sealed class PenBridge : IDisposable
{
    readonly NibLink _link;
    readonly SettingsStore _store;
    readonly object _lock = new();
    readonly System.Threading.Timer _watchdog;
    PenInjector _pen;
    bool _effects;
    ScreenMap? _map;
    PixelRect _target;
    string _targetName = "";
    double _firmness;
    bool _enabled, _inRange, _inContact, _testFeed;
    double _lastSample;
    long _injected, _errors;
    double _injectTicks;
    string _lastError = "";

    /// <summary>How long without samples before the pen counts as gone (if the iPad never says the Pencil left).</summary>
    const double RangeTimeout = 0.5;

    public PenBridge(NibLink link, SettingsStore store)
    {
        _link = link;
        _store = store;
        var s = store.Current;
        _effects = s.PenEffects;
        _pen = new PenInjector(_effects);   // created on the UI thread; injection works from any thread
        Apply(s);
        store.Changed += Apply;
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        link.Hello += _ => Remap();
        link.Pen += p => { if (!_testFeed) Handle(p); };
        link.StateChanged += (st, _) => { if (st != LinkState.Connected) LeaveRange(); };
        _watchdog = new System.Threading.Timer(_ => CheckRange(), null, 100, 100);
    }

    /// <summary>Pen input on or off (saved in settings).</summary>
    public bool Enabled
    {
        get => _enabled;
        set { if (value != _enabled) _store.Update(s => s.PenInput = value); }
    }

    public ScreenMap? Map => _map;
    /// <summary>Where the pen goes, in words: "Main monitor", "Monitor 2", "Region on Monitor 2".</summary>
    public string TargetName => _targetName;
    public bool InContact { get { lock (_lock) return _inContact; } }
    public long Injected => Interlocked.Read(ref _injected);
    public long Errors => Interlocked.Read(ref _errors);
    public string LastError => _lastError;
    /// <summary>Average time one injection call takes, in microseconds.</summary>
    public double InjectMicros { get { lock (_lock) return _injected > 0 ? _injectTicks / _injected * 1e6 : double.NaN; } }

    void Apply(NibSettings s)
    {
        lock (_lock)
        {
            if (!s.PenInput) LeaveRangeLocked();
            if (_testFeed) return;   // the end-to-end test keeps its own setup until it ends
            _enabled = s.PenInput;
            _firmness = s.Firmness;
            if (s.PenEffects != _effects)
            {
                LeaveRangeLocked();
                _pen.Dispose();
                _effects = s.PenEffects;
                _pen = new PenInjector(_effects);
            }
        }
        (_target, _targetName) = Target(s);
        Remap();
    }

    /// <summary>The monitor or region the iPad maps to. A region that's no longer on any screen is ignored.</summary>
    public static (PixelRect rect, string name) Target(NibSettings s)
    {
        var screens = Screen.AllScreens;
        var monitor = screens.FirstOrDefault(x => x.DeviceName == s.Monitor) ?? Screen.PrimaryScreen ?? screens[0];
        if (s.Region is { Width: >= 100, Height: >= 100 } r)
        {
            var rect = new Rectangle(r.X, r.Y, r.Width, r.Height);
            var on = screens.FirstOrDefault(x => x.Bounds.IntersectsWith(rect));
            if (on != null) return (new PixelRect(r.X, r.Y, r.Width, r.Height), "Region on " + MonitorName(on));
        }
        var b = monitor.Bounds;   // physical pixels (the app is per-monitor DPI aware)
        return (new PixelRect(b.X, b.Y, b.Width, b.Height), MonitorName(monitor));
    }

    public static string MonitorName(Screen s)
    {
        if (s.Primary) return "Main monitor";
        var digits = new string(s.DeviceName.Where(char.IsDigit).ToArray());
        return digits.Length > 0 ? "Monitor " + digits : s.DeviceName;
    }

    void OnDisplayChanged(object? sender, EventArgs e)
    {
        (_target, _targetName) = Target(_store.Current);
        Remap();
    }

    /// <summary>Works out the mapping again (new iPad surface or new target) and shows it on the iPad.</summary>
    public void Remap(HelloPacket? surface = null)
    {
        var h = surface ?? _link.LastHello;
        if (h is not { Width: > 0, Height: > 0 } hello) return;
        var map = new ScreenMap(hello.Width, hello.Height, _target);
        _map = map;
        _link.SendArea(map.Area);
    }

    public static PenState ToPenState(PenPacket p, ScreenMap map, double firmness)
    {
        var (x, y) = map.ToScreen(p.X, p.Y);
        var (tx, ty) = PenInjector.TiltFromAltAz(p.Altitude, p.Azimuth);
        // iOS measures barrel roll the opposite way round to Windows (checked by twisting a rotation brush in Moko)
        int rot = (int)Math.Round(-p.Roll * 180 / Math.PI);
        bool contact = p.Phase is PenPhase.Down or PenPhase.Move;
        bool inRange = p.Phase is PenPhase.Hover or PenPhase.Down or PenPhase.Move or PenPhase.Up;
        return new PenState(x, y, inRange, contact, contact ? NibSettings.Curve(p.Pressure, firmness) : 0, tx, ty, rot);
    }

    public void Handle(PenPacket p)
    {
        lock (_lock)
        {
            if (!_enabled || _map is not { } map) return;
            // Hover messages can arrive late, mid-stroke (iOS ends hover when the tip touches). Only Up/Cancel end a stroke.
            if (_inContact && p.Phase is PenPhase.Hover or PenPhase.HoverExit) return;
            var s = ToPenState(p, map, _firmness);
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

    /// <summary>
    /// For the tests: feed made-up samples as if they came from the iPad, with real ones ignored, mapped to the
    /// current settings' monitor or region.
    /// </summary>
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
            Apply(_store.Current);
        });
    }

    sealed class Restore(Action a) : IDisposable { public void Dispose() => a(); }

    public void Dispose()
    {
        _store.Changed -= Apply;
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        _watchdog.Dispose();
        lock (_lock) _pen.Dispose();
    }
}
