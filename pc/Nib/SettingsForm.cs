using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Nib.Input;

namespace Nib;

/// <summary>
/// The settings window: a dark, glassy page (Settings/settings.html, built into the exe) in a WebView2.
/// The page sends small JSON messages ("set", "useMonitor", "pickRegion"...), and this window keeps it up to date.
/// </summary>
public sealed class SettingsForm : Form
{
    static readonly Color Bg = Color.FromArgb(0x0B, 0x0B, 0x13);
    readonly TrayApp _app;
    readonly WebView2 _web = new();
    readonly System.Windows.Forms.Timer _liveTimer = new() { Interval = 33 };
    readonly TaskCompletionSource _ready = new();
    string _lastLive = "";

    /// <summary>Finishes when the page has loaded and has its settings.</summary>
    public Task Ready => _ready.Task;

    public SettingsForm(TrayApp app)
    {
        _app = app;
        Text = "Nib settings";
        BackColor = Bg;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        ClientSize = new Size(800, 980);
        MinimumSize = new Size(560, 600);
        Icon = LoadIcon();
        _web.Dock = DockStyle.Fill;
        _web.DefaultBackgroundColor = Bg;
        Controls.Add(_web);
        _liveTimer.Tick += (_, _) => PushLive();
        app.Store.Changed += OnSettingsChanged;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        _ = InitAsync();
    }

    public static Icon? LoadIcon()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("nib.ico");
        return s == null ? null : new Icon(s);
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = 1;
        DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));                 // dark title bar
        int caption = Bg.R | Bg.G << 8 | Bg.B << 16;
        DwmSetWindowAttribute(Handle, 35, ref caption, sizeof(int));              // title bar the same colour as the page
    }

    async Task InitAsync()
    {
        try
        {
            string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Nib", "WebView2");
            var env = await CoreWebView2Environment.CreateAsync(null, data);
            await _web.EnsureCoreWebView2Async(env);
            var core = _web.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsSwipeNavigationEnabled = false;
            core.WebMessageReceived += OnMessage;
            core.NewWindowRequested += (_, a) => a.Handled = true;
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("settings.html")!;
            using var r = new StreamReader(s);
            core.NavigateToString(r.ReadToEnd());
        }
        catch (Exception e)
        {
            _ready.TrySetException(e);
            MessageBox.Show(this, "The settings page couldn't start: " + e.Message + "\n\nNib needs the Microsoft Edge WebView2 Runtime, which comes with Windows 11.",
                "Nib", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    static object Monitors() => TrayApp.OrderedScreens().Select(s => new
    {
        id = s.DeviceName, name = PenBridge.MonitorName(s), x = s.Bounds.X, y = s.Bounds.Y, w = s.Bounds.Width, h = s.Bounds.Height, primary = s.Primary,
    }).ToArray();

    void Post(object message)
    {
        if (_web.CoreWebView2 == null || IsDisposed) return;
        _web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(message, SettingsStore.Json));
    }

    void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        JsonNode? m;
        try { m = JsonNode.Parse(e.WebMessageAsJson); } catch { return; }
        switch ((string?)m?["type"])
        {
            case "ready":
                string icon;
                using (var bmp = IconArt.App(104))
                using (var ms = new MemoryStream()) { bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png); icon = "data:image/png;base64," + Convert.ToBase64String(ms.ToArray()); }
                Post(new
                {
                    type = "init", settings = _app.Store.Current, monitors = Monitors(), icon, swapKey = _app.SwapKeyActive,
                    version = Application.ProductVersion.Split('+')[0],
                });
                _liveTimer.Start();
                _ready.TrySetResult();
                break;
            case "set" when m["patch"] is JsonObject patch:
                _app.Store.Patch(patch);
                break;
            case "useMonitor":
                var screen = Screen.AllScreens.FirstOrDefault(s => s.DeviceName == (string?)m["id"]);
                if (screen != null) _app.UseMonitor(screen);
                break;
            case "pickRegion":
                BeginInvoke(_app.PickRegion);   // after this message returns, so the page isn't blocked
                break;
            case "clearRegion":
                _app.Store.Update(s => s.Region = null);
                _app.ShowTarget();
                break;
            case "liveView":
                _app.ShowLive();
                break;
        }
    }

    void OnSettingsChanged(NibSettings s)
    {
        if (IsDisposed || !IsHandleCreated) return;
        BeginInvoke(() => Post(new { type = "settings", settings = s }));
    }

    void OnDisplayChanged(object? sender, EventArgs e)
    {
        if (IsDisposed || !IsHandleCreated) return;
        BeginInvoke(() => Post(new { type = "settings", settings = _app.Store.Current, monitors = Monitors() }));
    }

    void PushLive()
    {
        var snap = _app.Stats.Snapshot();
        var p = snap.LastPen;
        bool contact = p is { Phase: PenPhase.Down or PenPhase.Move };
        float raw = contact ? p!.Value.Pressure : 0;
        var msg = new
        {
            type = "live", state = snap.State, status = snap.Status, target = _app.Bridge.TargetName,
            contact, pressure = raw, curved = NibSettings.Curve(raw, _app.Store.Current.Firmness),
        };
        string json = JsonSerializer.Serialize(msg);
        if (json == _lastLive) return;   // only when something changed
        _lastLive = json;
        _web.CoreWebView2?.PostWebMessageAsJson(json);
    }

    /// <summary>For the test driver: a PNG of the page.</summary>
    public async Task CaptureAsync(string path)
    {
        await Ready;
        using var f = File.Create(path);
        await _web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, f);
    }

    /// <summary>For the test driver: run script in the page (clicking its controls like a person would).</summary>
    public async Task<string> EvalAsync(string script)
    {
        await Ready;
        return await _web.CoreWebView2.ExecuteScriptAsync(script);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _app.Store.Changed -= OnSettingsChanged;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        _liveTimer.Dispose();
        base.OnFormClosed(e);
    }
}
