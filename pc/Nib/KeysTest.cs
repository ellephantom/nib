using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Nib.Input;
using static Nib.Input.Native;

namespace Nib;

/// <summary>
/// Checks squeeze and double-tap end to end: made-up button packets go through Shortcuts, and a focused test window
/// records the keys that arrive, whether Alt is held during the eyedropper tap, and whether a menu bar would have opened.
/// </summary>
static class KeysTest
{
    const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105, WM_SYSCOMMAND = 0x112, SC_KEYMENU = 0xF100;
    const int VK_MENU = 0x12;

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern short GetKeyState(int vk);

    sealed class Capture : Form
    {
        public readonly List<string> Log = new();
        public string Result = "";

        public Capture()
        {
            Text = "Nib shortcut test (closes by itself)";
            FormBorderStyle = FormBorderStyle.None;
            TopMost = true;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(13, 13, 20);
            DoubleBuffered = true;
            KeyPreview = true;
        }

        void Add(string s) { lock (Log) Log.Add(s); }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case WM_KEYDOWN or WM_SYSKEYDOWN:
                    if (((long)m.LParam & (1L << 30)) == 0) Add($"down {KeyName((int)m.WParam)}");   // skip auto-repeat
                    break;
                case WM_KEYUP or WM_SYSKEYUP:
                    Add($"up {KeyName((int)m.WParam)}");
                    break;
                case WM_SYSCOMMAND when ((int)m.WParam & 0xFFF0) == SC_KEYMENU:
                    Add("MENU");
                    return;   // don't actually open anything
                case WM_POINTERDOWN:
                    Add(GetKeyState(VK_MENU) < 0 ? "pen down (Alt held)" : "pen down");
                    break;
                case WM_POINTERUP:
                    Add("pen up");
                    break;
            }
            base.WndProc(ref m);
        }

        static string KeyName(int vk) => vk switch { VK_MENU => "Alt", 0x11 => "Ctrl", 0x10 => "Shift", 0xE8 => "mask", >= 0x41 and <= 0x5A => ((char)vk).ToString(), _ => $"0x{vk:X2}" };

        public string[] Take() { lock (Log) { var r = Log.ToArray(); Log.Clear(); return r; } }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (var border = new Pen(Color.FromArgb(90, 200, 255), 2)) e.Graphics.DrawRectangle(border, 1, 1, Width - 3, Height - 3);
            TextRenderer.DrawText(e.Graphics, Text, Font, new Point(14, 12), Color.FromArgb(140, 140, 165));
            TextRenderer.DrawText(e.Graphics, Result, Font, new Rectangle(14, 40, Width - 28, Height - 50), Color.FromArgb(235, 235, 245),
                TextFormatFlags.WordBreak);
        }
    }

    public static string Run(TrayApp app, PenBridge bridge, Shortcuts shortcuts, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var form = (Capture)app.Ui.Invoke(() =>
        {
            var screen = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
            var f = new Capture { Size = new Size(760, 420) };
            f.Location = new Point(screen.X + (screen.Width - f.Width) / 2, screen.Y + (screen.Height - f.Height) / 2);
            f.Show();
            f.Activate();
            return f;
        });
        try
        {
            Thread.Sleep(400);
            var origin = (Point)app.Ui.Invoke(() => form.PointToScreen(Point.Empty));
            IntPtr root = (IntPtr)app.Ui.Invoke(() => form.Handle);
            var spot = (X: origin.X + 380, Y: origin.Y + 260);
            if (GetAncestor(WindowFromPoint(new POINT { X = spot.X, Y = spot.Y }), 2) != root)
                return JsonSerializer.Serialize(new { ok = false, error = "another window is covering the test window" });

            var report = new StringBuilder();
            var checks = new List<(string name, bool ok, string got)>();
            using (bridge.BeginTestFeed(new HelloPacket(1, 1366, 1024, 2, 60)))
            using (shortcuts.BeginTestFeed(TimeSpan.FromSeconds(1.2)))
            {
                var map = bridge.Map!;
                double t = 0;
                void Pen(PenPhase ph, int dx = 0)
                {
                    var (x, y) = map.ToIPad(spot.X + dx, spot.Y);
                    bridge.Handle(new PenPacket(ph, false, t += 1 / 240.0, x, y, ph is PenPhase.Down or PenPhase.Move ? 0.5f : 0, 1.2f, 0, 0, 0));
                }
                void Tap()
                {
                    Pen(PenPhase.Hover); Thread.Sleep(20);
                    Pen(PenPhase.Down); Thread.Sleep(10);
                    for (int i = 1; i <= 3; i++) { Pen(PenPhase.Move, i * 3); Thread.Sleep(5); }
                    Pen(PenPhase.Up, 9); Thread.Sleep(20);
                    Pen(PenPhase.HoverExit, 9);
                }
                void Button(byte kind) => shortcuts.Handle(new ButtonPacket(kind, ButtonPacket.Ended, -1, -1, 0));
                void Check(string name, string[] expected, int waitMs = 250)
                {
                    Thread.Sleep(waitMs);
                    var got = form.Take();
                    bool ok = got.SequenceEqual(expected);
                    checks.Add((name, ok, string.Join(", ", got)));
                    report.AppendLine($"{(ok ? "ok  " : "FAIL")} {name}: got [{string.Join(", ", got)}]{(ok ? "" : $" expected [{string.Join(", ", expected)}]")}");
                }

                // a pen tap gives the test window keyboard focus, like clicking it
                Tap();
                Thread.Sleep(200);
                bool focused = GetForegroundWindow() == root;
                form.Take();
                report.AppendLine($"test window has focus: {focused}");
                if (!focused) return JsonSerializer.Serialize(new { ok = false, error = "couldn't give the test window keyboard focus" });

                Button(ButtonPacket.Squeeze);
                Check("squeeze 1 -> eraser", ["down E", "up E"]);
                Button(ButtonPacket.Squeeze);
                Check("squeeze 2 -> brush", ["down B", "up B"]);

                Button(ButtonPacket.DoubleTap);
                Thread.Sleep(100);
                bool armed = shortcuts.EyedropperArmed;
                Tap();
                Check("double-tap, then tap to pick a colour", ["down Alt", "pen down (Alt held)", "pen up", "down mask", "up mask", "up Alt"]);
                report.AppendLine($"eyedropper armed after double-tap: {armed}, after the tap: {shortcuts.EyedropperArmed}");

                Button(ButtonPacket.DoubleTap);
                Thread.Sleep(100);
                Button(ButtonPacket.DoubleTap);
                Check("double-tap twice cancels", ["down Alt", "down mask", "up mask", "up Alt"]);

                Button(ButtonPacket.DoubleTap);
                Check("eyedropper times out by itself", ["down Alt", "down mask", "up mask", "up Alt"], 1700);

                Button(ButtonPacket.DoubleTap);
                Thread.Sleep(100);
                Button(ButtonPacket.Squeeze);
                Check("squeeze while eyedropper is on: Alt up first, then E", ["down Alt", "down mask", "up mask", "up Alt", "down E", "up E"]);
                Button(ButtonPacket.Squeeze);   // back to brush
                Thread.Sleep(250);
                form.Take();

                // the choices from settings: undo on squeeze, a recorded combination (Ctrl+Shift+S) on double-tap
                var saved = app.Store.Current;
                app.Store.Update(s => { s.Squeeze = ButtonAction.Undo; s.DoubleTap = ButtonAction.Custom; s.DoubleTapKeys = new KeyCombo(true, true, false, false, 0x53); });
                Thread.Sleep(50);
                Button(ButtonPacket.Squeeze);
                Check("squeeze set to undo", ["down Ctrl", "down Z", "up Z", "up Ctrl"]);
                Button(ButtonPacket.DoubleTap);
                Check("double-tap set to Ctrl+Shift+S", ["down Ctrl", "down Shift", "down S", "up S", "up Shift", "up Ctrl"]);
                app.Store.Update(s => { s.Squeeze = saved.Squeeze; s.DoubleTap = saved.DoubleTap; s.DoubleTapKeys = saved.DoubleTapKeys; });
            }

            bool pass = checks.All(c => c.ok);
            report.AppendLine(pass ? "PASS" : "FAIL");
            File.WriteAllText(Path.Combine(outDir, "keys.txt"), report.ToString());
            string png = Path.Combine(outDir, "keys.png");
            app.Ui.Invoke(() =>
            {
                form.Result = report.ToString();
                form.Refresh();
                using var bmp = new Bitmap(form.Width, form.Height);
                form.DrawToBitmap(bmp, new Rectangle(Point.Empty, form.Size));
                bmp.Save(png, System.Drawing.Imaging.ImageFormat.Png);
            });
            return JsonSerializer.Serialize(new { ok = pass, passed = checks.Count(c => c.ok), total = checks.Count, report = Path.Combine(outDir, "keys.txt"), png });
        }
        finally
        {
            app.Ui.Invoke(() => form.Close());
        }
    }
}
