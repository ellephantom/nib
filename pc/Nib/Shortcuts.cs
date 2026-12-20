using Nib.Input;
using LinkState = Nib.Input.LinkState;

namespace Nib;

public enum ToolMode { Brush, Eraser }

/// <summary>
/// Apple Pencil Pro squeeze and double-tap, as keyboard shortcuts, each doing the action chosen in settings:
/// brush/eraser switch (the brush and eraser keys), a one-shot eyedropper (Alt held until the next stroke ends,
/// a second gesture, or a timeout), undo, redo, or a recorded key combination.
/// The iPad gives the haptic tick itself, so it's felt even before the PC reacts.
/// </summary>
public sealed class Shortcuts : IDisposable
{
    readonly PenBridge _bridge;
    readonly SettingsStore _store;
    readonly object _lock = new();
    readonly System.Threading.Timer _timeout;
    NibSettings _settings;
    ToolMode _mode = ToolMode.Brush;
    bool _eyedropper, _testFeed;
    int _armId;
    string _lastAction = "none", _lastError = "";

    public TimeSpan EyedropperTimeout { get; set; } = TimeSpan.FromSeconds(6);

    public Shortcuts(NibLink link, PenBridge bridge, SettingsStore store)
    {
        _bridge = bridge;
        _store = store;
        _settings = store.Current;
        store.Changed += s => { lock (_lock) _settings = s; };
        _timeout = new System.Threading.Timer(_ => OnTimeout());
        link.Button += b => { if (!_testFeed) Handle(b); };
        link.StateChanged += (s, _) => { if (s != LinkState.Connected) Cancel("iPad disconnected"); };
        bridge.StrokeEnded += OnStrokeEnded;
    }

    public ToolMode Mode { get { lock (_lock) return _mode; } }
    public bool EyedropperArmed { get { lock (_lock) return _eyedropper; } }
    public string LastAction { get { lock (_lock) return _lastAction; } }
    public string LastError { get { lock (_lock) return _lastError; } }

    public static string Describe(ButtonAction a, KeyCombo? keys, NibSettings s) => a switch
    {
        ButtonAction.None => "nothing",
        ButtonAction.BrushEraser => $"brush/eraser ({s.BrushKey}/{s.EraserKey})",
        ButtonAction.Eyedropper => "eyedropper (Alt)",
        ButtonAction.Undo => "undo (Ctrl+Z)",
        ButtonAction.Redo => "redo (Ctrl+Shift+Z)",
        ButtonAction.Custom => keys?.ToString() ?? "keys not set",
        _ => a.ToString(),
    };

    public void Handle(ButtonPacket b)
    {
        if (b.Phase != ButtonPacket.Ended) return;   // act when the squeeze is let go / the double-tap is done, like the haptic
        if (!_bridge.Enabled) return;
        lock (_lock)
        {
            string gesture = b.Kind == ButtonPacket.Squeeze ? "squeeze" : "double-tap";
            var action = b.Kind == ButtonPacket.Squeeze ? _settings.Squeeze : _settings.DoubleTap;
            var keys = b.Kind == ButtonPacket.Squeeze ? _settings.SqueezeKeys : _settings.DoubleTapKeys;
            try
            {
                // Alt must be up before any other shortcut, or E would become Alt+E (a menu)
                if (_eyedropper && action != ButtonAction.Eyedropper) ReleaseLocked();
                switch (action)
                {
                    case ButtonAction.BrushEraser:
                        _mode = _mode == ToolMode.Brush ? ToolMode.Eraser : ToolMode.Brush;
                        string letter = _mode == ToolMode.Eraser ? _settings.EraserKey : _settings.BrushKey;
                        ushort vk = KeySender.VkFor(letter);
                        if (vk == 0) throw new InvalidOperationException($"no key for \"{letter}\" on this keyboard");
                        KeySender.Tap(vk);
                        _lastAction = $"{gesture}: {(_mode == ToolMode.Eraser ? "eraser" : "brush")} ({letter.ToUpperInvariant()})";
                        break;
                    case ButtonAction.Eyedropper:
                        if (_eyedropper)
                        {
                            ReleaseLocked();
                            _lastAction = $"{gesture}: eyedropper cancelled";
                        }
                        else
                        {
                            KeySender.Down(KeySender.VK_LMENU);
                            _eyedropper = true;
                            ++_armId;
                            _timeout.Change(EyedropperTimeout, Timeout.InfiniteTimeSpan);
                            _lastAction = $"{gesture}: eyedropper (holding Alt)";
                        }
                        break;
                    case ButtonAction.Undo:
                        KeySender.Combo(true, false, false, false, KeySender.VK_Z);
                        _lastAction = $"{gesture}: undo";
                        break;
                    case ButtonAction.Redo:
                        KeySender.Combo(true, true, false, false, KeySender.VK_Z);
                        _lastAction = $"{gesture}: redo";
                        break;
                    case ButtonAction.Custom when keys is { Key: > 0 } k:
                        KeySender.Combo(k.Ctrl, k.Shift, k.Alt, k.Win, k.Key);
                        _lastAction = $"{gesture}: {k}";
                        break;
                    default:
                        _lastAction = $"{gesture}: nothing";
                        break;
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

    public void Dispose()
    {
        Cancel("Nib closed");
        _timeout.Dispose();
    }
}
