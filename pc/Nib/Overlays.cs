using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Nib;

/// <summary>Full-desktop overlay for dragging out the region the iPad should draw on. Esc cancels.</summary>
public sealed class RegionPicker : Form
{
    Point? _start;
    Rectangle _sel;
    public Rectangle? Result { get; private set; }

    public RegionPicker()
    {
        var all = SystemInformation.VirtualScreen;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = all;
        TopMost = true;
        ShowInTaskbar = false;
        BackColor = Color.Black;
        Opacity = 0.55;
        DoubleBuffered = true;
        Cursor = Cursors.Cross;
        KeyPreview = true;
        Text = "Nib: pick a region";
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); }
        base.OnKeyDown(e);
    }

    protected override void OnMouseDown(MouseEventArgs e) { _start = e.Location; _sel = Rectangle.Empty; }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_start is not { } s) return;
        _sel = Rectangle.FromLTRB(Math.Min(s.X, e.X), Math.Min(s.Y, e.Y), Math.Max(s.X, e.X), Math.Max(s.Y, e.Y));
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (_start == null) return;
        _start = null;
        if (_sel.Width >= 200 && _sel.Height >= 150)
        {
            var r = _sel;
            r.Offset(Bounds.Location);   // to screen pixels
            Result = r;
            DialogResult = DialogResult.OK;
            Close();
        }
        else { _sel = Rectangle.Empty; Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var cyan = Color.FromArgb(90, 200, 255);
        using var font = new Font("Segoe UI Semibold", 16f);
        using var small = new Font("Segoe UI", 11f);
        foreach (var screen in Screen.AllScreens)
        {
            var b = screen.Bounds; b.Offset(-Bounds.X, -Bounds.Y);
            TextRenderer.DrawText(g, "Drag to choose where the iPad draws", font, new Rectangle(b.X, b.Y + 60, b.Width, 40), Color.White,
                TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(g, "Esc cancels · at least 200 × 150", small, new Rectangle(b.X, b.Y + 100, b.Width, 30), Color.FromArgb(200, 200, 215),
                TextFormatFlags.HorizontalCenter);
        }
        if (_sel.Width > 0 && _sel.Height > 0)
        {
            using (var fill = new SolidBrush(Color.FromArgb(70, cyan))) g.FillRectangle(fill, _sel);
            using (var pen = new Pen(cyan, 3)) g.DrawRectangle(pen, _sel);
            TextRenderer.DrawText(g, $"{_sel.Width} × {_sel.Height}", small, new Point(_sel.X + 10, _sel.Y + 8), Color.White);
        }
    }
}

/// <summary>
/// A brief, click-through outline of the area the iPad now draws on, with its name, after switching monitors or
/// picking a region. Fades out by itself.
/// </summary>
public sealed class TargetToast : Form
{
    static readonly Color Key = Color.FromArgb(1, 2, 3);
    readonly string _label;
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 30 };
    int _ticks;

    public TargetToast(Rectangle area, string label)
    {
        _label = label;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = area;
        TopMost = true;
        ShowInTaskbar = false;
        BackColor = Key;
        TransparencyKey = Key;
        DoubleBuffered = true;
        _timer.Tick += (_, _) =>
        {
            _ticks++;
            if (_ticks > 40) Opacity = Math.Max(0, 1 - (_ticks - 40) / 15.0);
            if (_ticks > 55) Close();
        };
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x20 | 0x80 | 0x08000000;   // WS_EX_TRANSPARENT (click-through), TOOLWINDOW, NOACTIVATE
            return cp;
        }
    }

    protected override void OnShown(EventArgs e) { base.OnShown(e); _timer.Start(); }
    protected override void OnFormClosed(FormClosedEventArgs e) { _timer.Dispose(); base.OnFormClosed(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var cyan = Color.FromArgb(90, 200, 255);
        using (var pen = new Pen(cyan, 4)) g.DrawRectangle(pen, 2, 2, Width - 4, Height - 4);
        using var font = new Font("Segoe UI Semibold", 15f);
        var size = TextRenderer.MeasureText(_label, font);
        var pill = new Rectangle((Width - size.Width) / 2 - 22, (Height - size.Height) / 2 - 12, size.Width + 44, size.Height + 24);
        using (var fill = new SolidBrush(Color.FromArgb(20, 20, 32))) g.FillRectangle(fill, pill);
        using (var edge = new Pen(cyan, 2)) g.DrawRectangle(edge, pill);
        TextRenderer.DrawText(g, _label, font, pill, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}

/// <summary>A system-wide keyboard shortcut (RegisterHotKey).</summary>
public sealed class HotKey : NativeWindow, IDisposable
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    const int WM_HOTKEY = 0x0312;
    const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_NOREPEAT = 0x4000;
    readonly Action _pressed;

    public bool Registered { get; }

    /// <summary>Ctrl+Alt+key. False in <see cref="Registered"/> if another program already has it.</summary>
    public HotKey(Keys key, Action pressed)
    {
        _pressed = pressed;
        CreateHandle(new CreateParams());
        Registered = RegisterHotKey(Handle, 1, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, (uint)key);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY) _pressed();
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        UnregisterHotKey(Handle, 1);
        DestroyHandle();
    }
}
