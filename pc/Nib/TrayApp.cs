using Nib.Input;
using LinkState = Nib.Input.LinkState;

namespace Nib;

/// <summary>The tray icon and its menu. No main window.</summary>
public sealed class TrayApp : ApplicationContext
{
    readonly NibLink _link;
    readonly LinkStats _stats;
    readonly PenBridge _bridge;
    readonly SettingsStore _store;
    readonly bool _testMode;
    readonly ToolStripMenuItem _penItem = new("Pen input") { CheckOnClick = true };
    readonly ToolStripMenuItem _drawOn = new("Draw on");
    readonly NotifyIcon _icon = new();
    readonly ToolStripMenuItem _statusItem = new() { Enabled = false };
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 250 };
    readonly Dictionary<LinkState, Icon> _icons = new();
    readonly HotKey? _swapKey;
    LinkState? _shown;
    LiveForm? _live;
    SettingsForm? _settingsForm;

    /// <summary>A control on the UI thread, for running work there from other threads (test driver).</summary>
    public Control Ui { get; } = new();
    public SettingsStore Store => _store;
    public PenBridge Bridge => _bridge;
    public LinkStats Stats => _stats;
    public NibLink Link => _link;
    public bool TestMode => _testMode;
    /// <summary>Whether Ctrl+Alt+M could be claimed (another program may already use it).</summary>
    public bool SwapKeyActive => _swapKey?.Registered == true;

    public TrayApp(NibLink link, LinkStats stats, PenBridge bridge, SettingsStore store, bool testMode)
    {
        _link = link;
        _stats = stats;
        _bridge = bridge;
        _store = store;
        _testMode = testMode;
        Ui.CreateControl();
        _ = Ui.Handle;

        MakeIcons();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnThemeChanged;
        var menu = new ContextMenuStrip();
        menu.Items.Add(_statusItem);
        menu.Items.Add(new ToolStripSeparator());
        _penItem.Checked = bridge.Enabled;
        _penItem.ToolTipText = "Off: the iPad still connects, but the Pencil doesn't move the pen in Windows";
        _penItem.CheckedChanged += (_, _) => _bridge.Enabled = _penItem.Checked;
        menu.Items.Add(_penItem);
        menu.Items.Add(_drawOn);
        _drawOn.DropDownOpening += (_, _) => FillDrawOn();
        _drawOn.DropDownItems.Add("(loading)");
        menu.Items.Add("Settings…", null, (_, _) => ShowSettings());
        menu.Items.Add("Live view", null, (_, _) => ShowLive());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit Nib", null, (_, _) => ExitThread());
        _icon.ContextMenuStrip = menu;
        _icon.DoubleClick += (_, _) => ShowSettings();
        _icon.Visible = !testMode;
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
        // the test copy leaves the shortcut to your own Nib
        if (!testMode) _swapKey = new HotKey(Keys.M, () => Ui.BeginInvoke(NextMonitor));
        Refresh();
    }

    void FillDrawOn()
    {
        _drawOn.DropDownItems.Clear();
        var s = _store.Current;
        foreach (var screen in OrderedScreens())
        {
            bool on = s.Region == null && (screen.Primary ? s.Monitor == "" || !Screen.AllScreens.Any(x => x.DeviceName == s.Monitor) : s.Monitor == screen.DeviceName);
            var item = new ToolStripMenuItem($"{PenBridge.MonitorName(screen)} ({screen.Bounds.Width} × {screen.Bounds.Height})") { Checked = on };
            var target = screen;
            item.Click += (_, _) => UseMonitor(target);
            _drawOn.DropDownItems.Add(item);
        }
        _drawOn.DropDownItems.Add(new ToolStripSeparator());
        var region = new ToolStripMenuItem(s.Region is { } r ? $"Region ({r.Width} × {r.Height})…" : "Pick a region…") { Checked = s.Region != null };
        region.Click += (_, _) => PickRegion();
        _drawOn.DropDownItems.Add(region);
        if (SwapKeyActive) _drawOn.DropDownItems.Add(new ToolStripMenuItem("Ctrl+Alt+M switches monitors") { Enabled = false });
    }

    /// <summary>Main monitor first, then the others left to right.</summary>
    public static Screen[] OrderedScreens() =>
        Screen.AllScreens.OrderByDescending(s => s.Primary).ThenBy(s => s.Bounds.X).ThenBy(s => s.Bounds.Y).ToArray();

    public void UseMonitor(Screen screen)
    {
        _store.Update(s => { s.Monitor = screen.Primary ? "" : screen.DeviceName; s.Region = null; });
        ShowTarget();
    }

    /// <summary>Ctrl+Alt+M: the next monitor (and back to whole monitors if a region was in use).</summary>
    public void NextMonitor()
    {
        var screens = OrderedScreens();
        var s = _store.Current;
        int now = Array.FindIndex(screens, x => s.Monitor == "" ? x.Primary : x.DeviceName == s.Monitor);
        var next = s.Region != null ? screens[Math.Max(now, 0)] : screens[(now + 1) % screens.Length];
        UseMonitor(next);
    }

    public void PickRegion()
    {
        using var picker = new RegionPicker();
        if (picker.ShowDialog() != DialogResult.OK || picker.Result is not { } r) return;
        var screen = Screen.FromRectangle(r);
        _store.Update(s =>
        {
            s.Region = new RegionSetting(r.X, r.Y, r.Width, r.Height);
            s.Monitor = screen.Primary ? "" : screen.DeviceName;
        });
        ShowTarget();
    }

    /// <summary>Briefly outlines the area the iPad now draws on (not in the test copy).</summary>
    public void ShowTarget()
    {
        if (_testMode) return;
        var (rect, name) = PenBridge.Target(_store.Current);
        new TargetToast(new Rectangle(rect.X, rect.Y, rect.Width, rect.Height), "Nib draws on: " + name).Show();
    }

    void MakeIcons()
    {
        bool light = IconArt.TaskbarIsLight();
        int size = SystemInformation.SmallIconSize.Width;   // 16 at 100% scaling, 20 at 125%, 24 at 150%...
        var old = _icons.Values.ToArray();
        foreach (var s in Enum.GetValues<LinkState>())
        {
            using var bmp = IconArt.Tray(size, IconArt.TrayColor(s, light));
            _icons[s] = IconArt.ToIcon(bmp);
        }
        _shown = null;
        foreach (var i in old) i.Dispose();
    }

    void OnThemeChanged(object? sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (e.Category is Microsoft.Win32.UserPreferenceCategory.General or Microsoft.Win32.UserPreferenceCategory.VisualStyle)
            Ui.BeginInvoke(() => { MakeIcons(); Refresh(); });
    }

    void Refresh()
    {
        var state = _link.State;
        string text = _link.StatusText;
        _statusItem.Text = text;
        if (_penItem.Checked != _bridge.Enabled) _penItem.Checked = _bridge.Enabled;
        _icon.Text = ("Nib: " + text).Length > 63 ? ("Nib: " + text)[..63] : "Nib: " + text;
        if (_shown != state) { _icon.Icon = _icons[state]; _shown = state; }
    }

    void Place(Form f)
    {
        if (!_testMode) return;
        f.StartPosition = FormStartPosition.Manual;
        f.Location = new Point(-20000, -20000);
        f.ShowInTaskbar = false;
    }

    public LiveForm ShowLive()
    {
        if (_live is { IsDisposed: false }) { _live.Activate(); return _live; }
        _live = new LiveForm(_stats);
        Place(_live);
        _live.Show();
        return _live;
    }

    public SettingsForm ShowSettings()
    {
        if (_settingsForm is { IsDisposed: false })
        {
            if (_settingsForm.WindowState == FormWindowState.Minimized) _settingsForm.WindowState = FormWindowState.Normal;
            _settingsForm.Activate();
            return _settingsForm;
        }
        _settingsForm = new SettingsForm(this);
        Place(_settingsForm);
        _settingsForm.Show();
        return _settingsForm;
    }

    protected override void ExitThreadCore()
    {
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnThemeChanged;
        _swapKey?.Dispose();
        _timer.Dispose();
        _icon.Visible = false;
        _icon.Dispose();
        _live?.Close();
        _settingsForm?.Close();
        base.ExitThreadCore();
    }
}
