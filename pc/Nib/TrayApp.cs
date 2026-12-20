using System.Drawing.Drawing2D;
using Nib.Input;
using LinkState = Nib.Input.LinkState;

namespace Nib;

/// <summary>The tray icon and its menu. No main window.</summary>
public sealed class TrayApp : ApplicationContext
{
    readonly NibLink _link;
    readonly LinkStats _stats;
    readonly PenBridge _bridge;
    readonly bool _testMode;
    readonly ToolStripMenuItem _penItem = new("Pen input") { CheckOnClick = true };
    readonly NotifyIcon _icon = new();
    readonly ToolStripMenuItem _statusItem = new() { Enabled = false };
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 250 };
    readonly Dictionary<LinkState, Icon> _icons = new();
    LinkState? _shown;
    LiveForm? _live;

    /// <summary>A control on the UI thread, for running work there from other threads (test driver).</summary>
    public Control Ui { get; } = new();

    public TrayApp(NibLink link, LinkStats stats, PenBridge bridge, bool testMode)
    {
        _link = link;
        _stats = stats;
        _bridge = bridge;
        _testMode = testMode;
        Ui.CreateControl();
        _ = Ui.Handle;

        foreach (var s in Enum.GetValues<LinkState>()) _icons[s] = MakeIcon(s);
        var menu = new ContextMenuStrip();
        menu.Items.Add(_statusItem);
        menu.Items.Add(new ToolStripSeparator());
        _penItem.Checked = bridge.Enabled;
        _penItem.ToolTipText = "Off: the iPad still connects, but the Pencil doesn't move the pen in Windows";
        _penItem.CheckedChanged += (_, _) => _bridge.Enabled = _penItem.Checked;
        menu.Items.Add(_penItem);
        menu.Items.Add("Live view", null, (_, _) => ShowLive());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit Nib", null, (_, _) => ExitThread());
        _icon.ContextMenuStrip = menu;
        _icon.DoubleClick += (_, _) => ShowLive();
        _icon.Visible = !testMode;
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
        Refresh();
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

    public LiveForm ShowLive()
    {
        if (_live is { IsDisposed: false }) { _live.Activate(); return _live; }
        _live = new LiveForm(_stats);
        if (_testMode)
        {
            _live.StartPosition = FormStartPosition.Manual;
            _live.Location = new Point(-20000, -20000);
            _live.ShowInTaskbar = false;
        }
        _live.Show();
        return _live;
    }

    static Icon MakeIcon(LinkState s)
    {
        var color = s switch
        {
            LinkState.Connected => Color.FromArgb(90, 200, 255),
            LinkState.NoApp => Color.FromArgb(255, 190, 80),
            _ => Color.FromArgb(150, 150, 165),
        };
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            // a pen nib: a pointed teardrop with a slit
            using var path = new GraphicsPath();
            path.AddBezier(16, 30, 9, 20, 6, 12, 9, 4);
            path.AddLine(9, 4, 23, 4);
            path.AddBezier(23, 4, 26, 12, 23, 20, 16, 30);
            using var brush = new SolidBrush(color);
            g.FillPath(brush, path);
            using var slit = new Pen(Color.FromArgb(20, 20, 30), 2.2f);
            g.DrawLine(slit, 16, 14, 16, 27);
            using var hole = new SolidBrush(Color.FromArgb(20, 20, 30));
            g.FillEllipse(hole, 13, 10, 6, 6);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    protected override void ExitThreadCore()
    {
        _timer.Dispose();
        _icon.Visible = false;
        _icon.Dispose();
        _live?.Close();
        base.ExitThreadCore();
    }
}
