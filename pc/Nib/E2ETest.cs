using System.Drawing.Drawing2D;
using System.Text;
using System.Text.Json;
using Nib.Input;
using static Nib.Input.Native;

namespace Nib;

/// <summary>
/// End-to-end check of the PC half: made-up iPad samples go through the real mapping and pen bridge into Windows,
/// and a small test window reads them back the way Photoshop does (pointer messages). Only from the test driver.
/// </summary>
static class E2ETest
{
    record Expected(int X, int Y, uint Pressure, int TiltX, int TiltY, uint Rotation);
    record Got(uint Flags, int X, int Y, uint Pressure, int TiltX, int TiltY, uint Rotation, uint History, double Time, uint Frame, ulong Perf);

    sealed class Capture : Form
    {
        public readonly List<Got> Samples = new();
        public string Result = "";

        public Capture()
        {
            Text = "Nib end-to-end test (closes by itself)";
            FormBorderStyle = FormBorderStyle.None;
            TopMost = true;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(13, 13, 20);
            DoubleBuffered = true;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg is WM_POINTERUPDATE or WM_POINTERDOWN or WM_POINTERUP)
            {
                uint id = (uint)((long)m.WParam & 0xFFFF);
                if (GetPointerType(id, out var type) && type == PT_PEN && GetPointerPenInfo(id, out var pi))
                {
                    double now = NibLink.PcNow;
                    uint n = Math.Max(pi.pointerInfo.historyCount, 1);
                    var hist = new POINTER_PEN_INFO[n];
                    if (n == 1 || !GetPointerPenInfoHistory(id, ref n, hist)) { hist = [pi]; n = 1; }
                    lock (Samples)
                        for (int k = (int)n - 1; k >= 0; k--)   // oldest first
                        {
                            var h = hist[k]; var i = h.pointerInfo;
                            Samples.Add(new Got(i.pointerFlags, i.ptPixelLocation.X, i.ptPixelLocation.Y, h.pressure,
                                h.tiltX, h.tiltY, h.rotation, pi.pointerInfo.historyCount, now, i.frameId, i.PerformanceCount));
                        }
                }
            }
            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var border = new Pen(Color.FromArgb(90, 200, 255), 2)) g.DrawRectangle(border, 1, 1, Width - 3, Height - 3);
            TextRenderer.DrawText(g, Text, Font, new Point(14, 12), Color.FromArgb(140, 140, 165));
            TextRenderer.DrawText(g, Result, Font, new Point(14, Height - 30), Color.FromArgb(235, 235, 245));
            var origin = PointToScreen(Point.Empty);
            Got[] all;
            lock (Samples) all = Samples.ToArray();
            using var pink = new SolidBrush(Color.FromArgb(255, 110, 200));
            using var hover = new Pen(Color.FromArgb(120, 90, 200, 255));
            foreach (var s in all)
            {
                float x = s.X - origin.X, y = s.Y - origin.Y;
                if ((s.Flags & POINTER_FLAG_INCONTACT) != 0)
                {
                    float r = 2 + s.Pressure / 1024f * 9;
                    g.FillEllipse(pink, x - r, y - r, 2 * r, 2 * r);
                    // a tick showing the tilt direction and the rotation
                    double a = s.Rotation * Math.PI / 180;
                    using var tick = new Pen(Color.FromArgb(200, 255, 255, 255), 1);
                    g.DrawLine(tick, x, y + 26, x + (float)Math.Sin(a) * 10, y + 26 - (float)Math.Cos(a) * 10);
                }
                else g.DrawEllipse(hover, x - 4, y - 4, 8, 8);
            }
        }
    }

    public static string Run(TrayApp app, PenBridge bridge, string outDir)
    {
        Directory.CreateDirectory(outDir);
        // the test window goes in the middle of the monitor or region the settings map to
        var settings = app.Store.Current;
        var (target, targetName) = PenBridge.Target(settings);
        if (target.Width < 860 || target.Height < 500)
            return JsonSerializer.Serialize(new { ok = false, error = $"the target ({target.Width} x {target.Height}) is too small for the 820 x 460 test window" });
        var form = (Capture)app.Ui.Invoke(() =>
        {
            var screen = new Rectangle(target.X, target.Y, target.Width, target.Height);
            var f = new Capture { Size = new Size(820, 460) };
            f.Location = new Point(screen.X + (screen.Width - f.Width) / 2, screen.Y + (screen.Height - f.Height) / 2);
            f.Show();
            f.Activate();
            return f;
        });
        try
        {
            Thread.Sleep(400);   // let it appear
            var origin = (Point)app.Ui.Invoke(() => form.PointToScreen(Point.Empty));
            IntPtr root = (IntPtr)app.Ui.Invoke(() => form.Handle);

            // the stroke: a wave across the window
            const int N = 48;
            var pts = Enumerable.Range(0, N).Select(i =>
                (X: origin.X + 70 + i * 14, Y: origin.Y + 230 + (int)Math.Round(Math.Sin(i / 5.0) * 110))).ToArray();
            foreach (var p in new[] { pts[0], pts[N / 2], pts[^1] })
            {
                var top = GetAncestor(WindowFromPoint(new POINT { X = p.X, Y = p.Y }), 2);
                if (top != root)
                {
                    var name = new StringBuilder(256);
                    GetWindowText(top, name, 256);
                    return JsonSerializer.Serialize(new { ok = false, error = $"another window is covering the test window: \"{name}\"" });
                }
            }

            // known angle sets: altitude, azimuth (degrees) -> Windows tilt X, Y
            var tilts = new (double alt, double az, int tx, int ty)[]
            {
                (90, 0, 0, 0), (45, 0, 45, 0), (45, 90, 0, 45), (45, 180, -45, 0), (45, 270, 0, -45), (60, 0, 30, 0), (60, 90, 0, 30),
            };
            var surface = new HelloPacket(1, 1366, 1024, 2, 60);
            var expected = new List<Expected>();
            var injectTimes = new List<double>();
            double D2R = Math.PI / 180;
            ScreenMap map;
            using (bridge.BeginTestFeed(surface))
            {
                map = bridge.Map!;
                double t = 0;
                PenPacket Pkt(PenPhase ph, (int X, int Y) p, float pressure, double alt, double az, double rollDeg)
                {
                    var (x, y) = map.ToIPad(p.X, p.Y);
                    return new PenPacket(ph, false, t += 1 / 240.0, x, y, pressure, (float)(alt * D2R), (float)(az * D2R), (float)(rollDeg * D2R), 0);
                }

                for (int i = 0; i < 6; i++)   // hover in from the left
                {
                    bridge.Handle(Pkt(PenPhase.Hover, (pts[0].X - 60 + i * 10, pts[0].Y), 0, 90, 0, 0));
                    Thread.Sleep(16);
                }
                for (int i = 0; i < N; i++)
                {
                    var tl = tilts[i % tilts.Length];
                    float pressure = (i + 1) / (float)N;
                    int rollDeg = (i * 23) % 360;
                    double roll = rollDeg > 180 ? rollDeg - 360 : rollDeg;   // iOS gives -180..180
                    bridge.Handle(Pkt(i == 0 ? PenPhase.Down : PenPhase.Move, pts[i], pressure, tl.alt, tl.az, roll));
                    injectTimes.Add(NibLink.PcNow);
                    expected.Add(new Expected(pts[i].X, pts[i].Y, (uint)Math.Clamp(MathF.Round(NibSettings.Curve(pressure, settings.Firmness) * 1024f), 1, 1024), tl.tx, tl.ty, (uint)((360 - rollDeg) % 360)));
                    if (i % 4 == 3) Thread.Sleep(16);   // the iPad sends bursts of 4 samples once per 60 Hz frame
                }
                bridge.Handle(Pkt(PenPhase.Up, pts[^1], 0, 90, 0, 0));
                bridge.Handle(Pkt(PenPhase.HoverExit, pts[^1], 0, 90, 0, 0));
                Thread.Sleep(400);
            }

            Got[] got;
            lock (form.Samples) got = form.Samples.DistinctBy(g => g.Frame).ToArray();
            var contact = got.Where(g => (g.Flags & POINTER_FLAG_INCONTACT) != 0).ToArray();
            var report = new StringBuilder();
            report.AppendLine($"target {targetName}, firmness {settings.Firmness:0.00}; mapped {map.Screen.Width}x{map.Screen.Height} at {map.Screen.X},{map.Screen.Y} (expected {target.Width}x{target.Height} at {target.X},{target.Y}); iPad band x {map.Area.X:0.000} y {map.Area.Y:0.000} w {map.Area.Width:0.000} h {map.Area.Height:0.000}");
            report.AppendLine($"received {got.Length} pen messages, {contact.Length} in contact (sent {N}); max history {got.Select(g => g.History).DefaultIfEmpty(0u).Max()}");
            int bad = 0, maxPos = 0;
            var delays = new List<double>();
            for (int i = 0; i < Math.Min(N, contact.Length); i++)
            {
                var e = expected[i]; var g = contact[i];
                int pos = Math.Max(Math.Abs(e.X - g.X), Math.Abs(e.Y - g.Y));
                maxPos = Math.Max(maxPos, pos);
                bool ok = pos <= 1 && e.Pressure == g.Pressure && e.TiltX == g.TiltX && e.TiltY == g.TiltY && e.Rotation == g.Rotation;
                delays.Add((g.Time - injectTimes[i]) * 1000);
                report.AppendLine($"  #{i} frame {g.Frame} delay {(g.Time - injectTimes[i]) * 1000:0.00} ms (history {g.History})");
                if (!ok)
                {
                    bad++;
                    report.AppendLine($"  #{i}: expected {e} got x {g.X} y {g.Y} p {g.Pressure} tilt {g.TiltX},{g.TiltY} rot {g.Rotation}");
                }
            }
            bool hoverSeen = got.Any(g => (g.Flags & POINTER_FLAG_INCONTACT) == 0 && (g.Flags & POINTER_FLAG_INRANGE) != 0);
            bool upSeen = got.Any(g => (g.Flags & POINTER_FLAG_UP) != 0);
            bool mapOk = map.Screen == target;   // the mapping uses exactly the chosen monitor or region
            bool pass = contact.Length == N && bad == 0 && hoverSeen && upSeen && mapOk;
            double avgDelay = delays.Count > 0 ? delays.Average() : double.NaN;
            double maxDelay = delays.Count > 0 ? delays.Max() : double.NaN;
            report.AppendLine($"mismatches {bad}, worst position error {maxPos} px, hover {(hoverSeen ? "yes" : "no")}, lift {(upSeen ? "yes" : "no")}");
            report.AppendLine($"Nib to test window: avg {avgDelay:0.00} ms, max {maxDelay:0.00} ms");
            report.AppendLine(pass ? "PASS" : "FAIL");
            File.WriteAllText(Path.Combine(outDir, "e2e.txt"), report.ToString());

            string png = Path.Combine(outDir, "e2e.png");
            app.Ui.Invoke(() =>
            {
                form.Result = $"{(pass ? "PASS" : "FAIL")}: {contact.Length}/{N} samples, {bad} mismatches, delivery avg {avgDelay:0.00} ms";
                form.Refresh();
                using var bmp = new Bitmap(form.Width, form.Height);
                form.DrawToBitmap(bmp, new Rectangle(Point.Empty, form.Size));
                bmp.Save(png, System.Drawing.Imaging.ImageFormat.Png);
            });
            return JsonSerializer.Serialize(new
            {
                ok = pass, target = targetName, mapOk, received = contact.Length, sent = N, mismatches = bad, worstPositionPx = maxPos, hoverSeen, upSeen,
                deliveryAvgMs = Math.Round(avgDelay, 3), deliveryMaxMs = Math.Round(maxDelay, 3), report = Path.Combine(outDir, "e2e.txt"), png,
            });
        }
        finally
        {
            app.Ui.Invoke(() => form.Close());
        }
    }
}
