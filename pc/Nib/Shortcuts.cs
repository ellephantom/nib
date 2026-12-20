using Nib.Input;
using LinkState = Nib.Input.LinkState;

namespace Nib;

public enum ToolMode { Brush, Eraser }

/// <summary>
/// Apple Pencil Pro squeeze and double-tap, as keyboard shortcuts in Photoshop and Moko:
/// squeeze switches between brush (B) and eraser (E); double-tap is a one-shot eyedropper:
/// Alt is held until the next stroke ends (that tap picks the colour), a second double-tap, or a timeout.
/// The iPad gives the haptic tick itself, so it's felt even before the PC reacts.
/// </summary>
public sealed class Shortcuts : IDisposable
{
    readonly PenBridge _bridge;
    readonly object _lock = new();
    readonly System.Threading.Timer _timeout;
    ToolMode _mode = ToolMode.Brush;
    bool _eyedropper, _testFeed;
    int _armId;
    string _lastAction = "none", _lastError = "";
    int _squeezes, _doubleTaps;

    public TimeSpan EyedropperTimeout { get; set; } = TimeSpan.FromSeconds(6);

    public Shortcuts(NibLink link, PenBridge bridge)
    {
        _bridge = bridge;
        _timeout = new System.Threading.Timer(_ => OnTimeout());
        link.Button += b => { if (!_testFeed) Handle(b); };
        link.StateChanged += (s, _) => { if (s != LinkState.Connected) Cancel("iPad disconnected"); };
        bridge.StrokeEnded += OnStrokeEnded;
    }

    public ToolMode Mode { get { lock (_lock) return _mode; } }
    public bool EyedropperArmed { get { lock (_lock) return _eyedropper; } }
    public string LastAction { get { lock (_lock) return _lastAction; } }
    public string LastError { get { lock (_lock) return _lastError; } }

    public void Handle(ButtonPacket b)
    {
        if (b.Phase != ButtonPacket.Ended) return;   // act when the squeeze is let go / the double-tap is done, like the haptic
        if (!_bridge.Enabled) return;
        lock (_lock)
        {
            try
            {
                if (b.Kind == ButtonPacket.Squeeze)
                {
                    _squeezes++;
                    if (_eyedropper) ReleaseLocked();   // Alt must be up first, or E would become Alt+E (a menu)
                    _mode = _mode == ToolMode.Brush ? ToolMode.Eraser : ToolMode.Brush;
                    KeySender.Tap(_mode == ToolMode.Eraser ? KeySender.VK_E : KeySender.VK_B);
                    _lastAction = _mode == ToolMode.Eraser ? "squeeze: eraser (E)" : "squeeze: brush (B)";
                }
                else if (b.Kind == ButtonPacket.DoubleTap)
                {
                    _doubleTaps++;
                    if (_eyedropper)
                    {
                        ReleaseLocked();
                        _lastAction = "double-tap: eyedropper cancelled";
                    }
                    else
                    {
                        KeySender.Down(KeySender.VK_LMENU);
                        _eyedropper = true;
                        ++_armId;
                        _timeout.Change(EyedropperTimeout, Timeout.InfiniteTimeSpan);
                        _lastAction = "double-tap: eyedropper (holding Alt)";
                    }
                }
            }
            catch (Exception e) { _lastError = e.Message; }
        }
    }

    void OnStrokeEnded()
    {
        int id;
        lock (_lock) { if (!_eyedropper) return; id = _armId; }
        // a short pause so the app has handled the lift (with Alt still down) before Alt goes up
        _ = Task.Delay(40).ContinueWith(_ =>
        {
            lock (_lock)
            {
                if (!_eyedropper || id != _armId) return;
                ReleaseLocked();
                _lastAction = "eyedropper: colour picked";
            }
        });
    }

    void OnTimeout()
    {
        if (_bridge.InContact) { _timeout.Change(TimeSpan.FromMilliseconds(250), Timeout.InfiniteTimeSpan); return; }   // never mid-stroke
        Cancel("eyedropper timed out");
    }

    void Cancel(string why)
    {
        lock (_lock)
        {
            if (!_eyedropper) return;
            ReleaseLocked();
            _lastAction = why;
        }
    }

    void ReleaseLocked()
    {
        _eyedropper = false;
        _armId++;
        _timeout.Change(Timeout.Infinite, Timeout.Infinite);
        try { KeySender.ReleaseAlt(); } catch (Exception e) { _lastError = e.Message; }
    }

    /// <summary>For the test: real squeezes and double-taps are ignored, and the eyedropper times out sooner.</summary>
    public IDisposable BeginTestFeed(TimeSpan timeout)
    {
        var before = EyedropperTimeout;
        _testFeed = true;
        EyedropperTimeout = timeout;
        lock (_lock) _mode = ToolMode.Brush;
        return new Restore(() => { Cancel("test ended"); _testFeed = false; EyedropperTimeout = before; });
    }

    sealed class Restore(Action a) : IDisposable { public void Dispose() => a(); }

    public (int squeezes, int doubleTaps) Counts { get { lock (_lock) return (_squeezes, _doubleTaps); } }

    public void Dispose()
    {
        Cancel("Nib closed");
        _timeout.Dispose();
    }
}
