using System.Drawing.Drawing2D;
using Nib.Input;
using LinkState = Nib.Input.LinkState;

namespace Nib;

/// <summary>Live view: link status, timing, the last Pencil values and a preview of the iPad surface.</summary>
public sealed class LiveForm : Form
{
    static readonly Color Bg = Color.FromArgb(13, 13, 20);
    static readonly Color Panel = Color.FromArgb(24, 24, 36);
    static readonly Color Text1 = Color.FromArgb(235, 235, 245);
    static readonly Color Text2 = Color.FromArgb(140, 140, 165);
    static readonly Color Cyan = Color.FromArgb(90, 200, 255);
    static readonly Color Pink = Color.FromArgb(255, 110, 200);
    static readonly Color Amber = Color.FromArgb(255, 190, 80);

    readonly LinkStats _stats;
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 33 };
    readonly Font _big, _label, _mono;

    public LiveForm(LinkStats stats)
    {
        _stats = stats;
        Text = "Nib: live view";
        Icon = SettingsForm.LoadIcon();
        BackColor = Bg;
        DoubleBuffered = true;
        FormBorderStyle = FormBorderStyle.Sizable;
        ClientSize = new Size(1060, 560);
        MinimumSize = new Size(800, 420);
        StartPosition = FormStartPosition.CenterScreen;
        _big = new Font("Segoe UI Semibold", 15f);
        _label = new Font("Segoe UI", 9.5f);
        _mono = new Font("Cascadia Mono", 10f);
        if (_mono.Name != "Cascadia Mono") _mono = new Font("Consolas", 10f);
        _timer.Tick += (_, _) => Invalidate();
        _timer.Start();
    }

    protected override void OnFormClosed(FormClosedEventArgs e) { _timer.Dispose(); base.OnFormClosed(e); }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = 1;
        DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));   // DWMWA_USE_IMMERSIVE_DARK_MODE
    }

    static string Ms(double v) => double.IsNaN(v) ? "-" : $"{v:0.0} ms";
    static int Deg(float r) => (int)Math.Round(r * 180 / Math.PI);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        var s = _stats.Snapshot();
        float scale = DeviceDpi / 96f;
        float pad = 18 * scale;

        // left column
        var left = new RectangleF(pad, pad, 330 * scale, ClientSize.Height - 2 * pad);
        Fill(g, left, Panel, 14 * scale);
        float x = left.X + 16 * scale, y = left.Y + 14 * scale;
        var stateColor = s.State == nameof(LinkState.Connected) ? Cyan : s.State == nameof(LinkState.NoApp) ? Amber : Text2;
        using (var b = new SolidBrush(stateColor)) g.FillEllipse(b, x, y + 7 * scale, 10 * scale, 10 * scale);
        Draw(g, s.Status, _big, Text1, x + 18 * scale, y);
        y += 40 * scale;

        void Row(string k, string v)
        {
            Draw(g, k, _label, Text2, x, y + 1 * scale);
            Draw(g, v, _mono, Text1, x + 128 * scale, y);
            y += 23 * scale;
        }

        Row("iPad surface", s.Hello is { } h ? $"{h.Width:0} x {h.Height:0} pt, {h.Fps:0} Hz" : "-");
        Row("Samples / s", s.SamplesPerSecond.ToString());
        Row("Round trip", Ms(s.RttMs));
        Row("Pen latency", s.LatencySamples > 0 ? $"{Ms(s.LatencyAvgMs)} (95%: {s.LatencyP95Ms:0.0})" : "draw to measure");
        Row("Pen input", !s.PenInput ? "off (tray menu)" : s.Screen is { } scr ? $"on: {s.Target}, {scr.Width} x {scr.Height}" : "on, waiting for iPad");
        if (s.InjectErrors > 0) Row("Pen errors", $"{s.InjectErrors}: {s.LastInjectError}");
        y += 8 * scale;
        if (s.LastPen is { } p)
        {
            Row("Pencil", p.Phase switch { PenPhase.Down or PenPhase.Move => "touching", PenPhase.Hover => "hovering", _ => "away" });
            Row("Position", $"{p.X:0.000}, {p.Y:0.000}");
            Row("Pressure", $"{p.Pressure:0.000}");
            Row("Altitude", $"{Deg(p.Altitude)}\u00B0");
            Row("Azimuth", $"{Deg(p.Azimuth)}\u00B0");
            Row("Barrel roll", $"{Deg(p.Roll)}\u00B0");
            Row("Hover height", $"{p.Z:0.00}");
        }
        else Row("Pencil", "no data yet");
        y += 8 * scale;
        Row("Squeezes", s.Squeezes.ToString());
        Row("Double-taps", s.DoubleTaps.ToString());
        Row("Last button", s.LastButton);
        Row("Tool", s.Eyedropper ? "eyedropper (Alt held)" : s.Tool == nameof(ToolMode.Eraser) ? "eraser" : "brush");
        Row("Shortcut", s.LastShortcut);
        if (s.ShortcutError.Length > 0) Row("Key error", s.ShortcutError);

        // preview of the iPad surface
        var area = new RectangleF(left.Right + pad, pad, ClientSize.Width - left.Right - 2 * pad, ClientSize.Height - 2 * pad);
        float aspect = s.Hello is { Width: > 0, Height: > 0 } hh ? hh.Width / hh.Height : 4f / 3f;
        float w = Math.Min(area.Width, area.Height * aspect), hgt = w / aspect;
        var surf = new RectangleF(area.X + (area.Width - w) / 2, area.Y + (area.Height - hgt) / 2, w, hgt);
        Fill(g, surf, Color.Black, 12 * scale);
        using (var border = new Pen(Color.FromArgb(50, 50, 70), 1.5f * scale)) Round(g, border, surf, 12 * scale);

        var trail = _stats.Trail();
        var state = g.Save();
        g.SetClip(surf);
        if (s.Area is { } ar && (ar.Width < 0.999f || ar.Height < 0.999f))
        {
            // the part of the iPad that maps to the screen; the rest is dimmed
            var band = new RectangleF(surf.X + ar.X * surf.Width, surf.Y + ar.Y * surf.Height, ar.Width * surf.Width, ar.Height * surf.Height);
            using var outside = new Region(surf);
            outside.Exclude(band);
            using (var dim = new SolidBrush(Color.FromArgb(22, 22, 32))) g.FillRegion(dim, outside);
            using var edge = new Pen(Color.FromArgb(90, Cyan), 1f * scale) { DashStyle = DashStyle.Dash };
            g.DrawRectangle(edge, band.X, band.Y, band.Width, band.Height);
        }
        using var ink = new Pen(Pink) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        for (int i = 1; i < trail.Length; i++)
        {
            var a = trail[i - 1]; var bpt = trail[i];
            if (!a.Contact || !bpt.Contact) continue;
            ink.Width = (1 + bpt.Pressure * 10) * scale;
            ink.Color = Color.FromArgb((int)(60 + 195 * i / (float)trail.Length), Pink);
            g.DrawLine(ink, P(surf, a), P(surf, bpt));
        }
        if (trail.Length > 0 && s.LastPen is { } lp && lp.Phase != PenPhase.HoverExit && lp.Phase != PenPhase.Up)
        {
            var c = P(surf, trail[^1]);
            float r = (lp.Phase == PenPhase.Hover ? 9 : 5 + lp.Pressure * 10) * scale;
            using var ring = new Pen(Cyan, 2 * scale);
            g.DrawEllipse(ring, c.X - r, c.Y - r, 2 * r, 2 * r);
        }
        g.Restore(state);
    }

    static PointF P(RectangleF r, PointSample p) => new(r.X + p.X * r.Width, r.Y + p.Y * r.Height);

    static void Draw(Graphics g, string s, Font f, Color c, float x, float y) =>
        TextRenderer.DrawText(g, s, f, new Point((int)x, (int)y), c, TextFormatFlags.NoPadding);

    static GraphicsPath Path(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    static void Fill(Graphics g, RectangleF r, Color c, float rad) { using var p = Path(r, rad); using var b = new SolidBrush(c); g.FillPath(b, p); }
    static void Round(Graphics g, Pen pen, RectangleF r, float rad) { using var p = Path(r, rad); g.DrawPath(pen, p); }
}
