using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Microsoft.Win32;
using Nib.Input;
using LinkState = Nib.Input.LinkState;

namespace Nib;

/// <summary>
/// Draws Nib's "Hover rings" icon (a pencil tip over ripples) at any size: the glass app tile, and a bolder flat
/// glyph for the tray. Geometry matches the design canvas (a 120-unit box).
/// </summary>
public static class IconArt
{
    static readonly Color C1 = Color.FromArgb(0x5A, 0xC8, 0xFF), C2 = Color.FromArgb(0x4D, 0xE3, 0xB4);

    /// <summary>Tray colours per state, deeper on a light taskbar so they keep their contrast.</summary>
    public static Color TrayColor(LinkState s, bool lightTaskbar) => s switch
    {
        LinkState.Connected => lightTaskbar ? Color.FromArgb(0x1C, 0x8F, 0xD0) : Color.FromArgb(0x5A, 0xC8, 0xFF),
        LinkState.NoApp => lightTaskbar ? Color.FromArgb(0xD0, 0x8A, 0x12) : Color.FromArgb(0xFF, 0xBE, 0x50),
        _ => lightTaskbar ? Color.FromArgb(0x6A, 0x6A, 0x80) : Color.FromArgb(0x9A, 0x9A, 0xB0),
    };

    public static bool TaskbarIsLight()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("SystemUsesLightTheme") is int v && v == 1;
        }
        catch { return false; }
    }

    static GraphicsPath Tip(bool tray)
    {
        var p = new GraphicsPath();
        if (tray)
        {
            p.AddLines(new PointF[] { new(42, 4), new(78, 4), new(78, 30), new(63.8f, 64) });
            p.AddBezier(63.8f, 64, 61.267f, 68.667f, 58.733f, 68.667f, 56.2f, 64);
            p.AddLines(new PointF[] { new(56.2f, 64), new(42, 30) });
        }
        else
        {
            p.AddLines(new PointF[] { new(45, 8), new(75, 8), new(75, 30), new(62.6f, 66) });
            p.AddBezier(62.6f, 66, 60.867f, 69.333f, 59.133f, 69.333f, 57.4f, 66);
            p.AddLines(new PointF[] { new(57.4f, 66), new(45, 30) });
        }
        p.CloseFigure();
        return p;
    }

    static LinearGradientBrush Diagonal(RectangleF r) =>
        new(new PointF(r.Left, r.Top), new PointF(r.Right, r.Bottom), C1, C2);

    static RectangleF Ellipse(float cx, float cy, float rx, float ry) => new(cx - rx, cy - ry, 2 * rx, 2 * ry);

    /// <summary>The flat tray glyph in one colour.</summary>
    public static Bitmap Tray(int size, Color color)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        Setup(g, size);
        using var brush = new SolidBrush(color);
        using (var tip = Tip(true)) g.FillPath(brush, tip);
        using (var ring = new Pen(color, 10)) g.DrawEllipse(ring, Ellipse(60, 95, 38, 13));
        g.FillEllipse(brush, Ellipse(60, 95, 10, 4));
        return bmp;
    }

    /// <summary>The glass app tile.</summary>
    public static Bitmap App(int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        Setup(g, size);

        using var tile = Rounded(new RectangleF(2, 2, 116, 116), 28);
        using (var b = new LinearGradientBrush(new PointF(0, 2), new PointF(0, 118), Color.FromArgb(0x24, 0x24, 0x3C), Color.FromArgb(0x0C, 0x0C, 0x16)))
            g.FillPath(b, tile);
        using (var glowPath = new GraphicsPath())
        {
            glowPath.AddEllipse(Ellipse(60, 2 + 116 * 0.56f, 116 * 0.55f, 116 * 0.55f));
            using var glow = new PathGradientBrush(glowPath)
            {
                CenterColor = Color.FromArgb((int)(255 * 0.30), C1),
                SurroundColors = [Color.FromArgb(0, C1)],
                // fade out quickly from the centre, like the canvas's radial gradient on a dark tile
                Blend = new Blend { Positions = [0f, 0.45f, 0.8f, 1f], Factors = [0f, 0.12f, 0.5f, 1f] },
            };
            var clip = g.Clip;
            g.SetClip(tile);
            g.FillPath(glow, glowPath);
            g.Clip = clip;
        }

        // the glyph: 82% size, centred, like the canvas
        var state = g.Save();
        g.TranslateTransform(10.8f, 10.8f);
        g.ScaleTransform(0.82f, 0.82f);
        using (var tip = Tip(false))
        {
            using (var b = Diagonal(tip.GetBounds())) g.FillPath(b, tip);
            using var facet = new GraphicsPath();
            facet.AddLines(new PointF[] { new(45, 8), new(60, 8), new(60, 69.5f) });
            facet.AddBezier(60, 69.5f, 59.067f, 69.167f, 58.2f, 68, 57.4f, 66);
            facet.AddLine(57.4f, 66, 45, 30);
            facet.CloseFigure();
            using (var white = new SolidBrush(Color.FromArgb(51, 255, 255, 255))) g.FillPath(white, facet);
            using (var band = new SolidBrush(Color.FromArgb(46, 0, 0, 0))) g.FillRectangle(band, 45, 28, 30, 3.5f);
        }
        void Ring(float rx, float ry, float width, float alpha)
        {
            var r = Ellipse(60, 92, rx, ry);
            var box = RectangleF.Inflate(r, width / 2, width / 2);
            int a = (int)Math.Round(alpha * 255);
            using var b = new LinearGradientBrush(new PointF(box.Left, box.Top), new PointF(box.Right, box.Bottom),
                Color.FromArgb(a, C1), Color.FromArgb(a, C2));
            using var pen = new Pen(b, width);
            g.DrawEllipse(pen, r);
        }
        Ring(38, 11, 4.5f, 0.4f);
        Ring(23, 6.8f, 5, 0.8f);
        using (var dot = Diagonal(Ellipse(60, 92, 8, 2.6f))) g.FillEllipse(dot, Ellipse(60, 92, 8, 2.6f));
        g.Restore(state);

        // glass: a soft top highlight and a thin bright edge
        using (var hl = new GraphicsPath())
        {
            hl.AddArc(2, 2, 56, 56, 180, 90);
            hl.AddArc(62, 2, 56, 56, 270, 90);
            hl.AddLine(118, 30, 118, 42);
            hl.AddBezier(118, 42, 80, 50, 40, 50, 2, 42);
            hl.CloseFigure();
            using var b = new SolidBrush(Color.FromArgb(15, 255, 255, 255));
            g.FillPath(b, hl);
        }
        using (var edge = Rounded(new RectangleF(2.75f, 2.75f, 114.5f, 114.5f), 27.25f))
        using (var pen = new Pen(Color.FromArgb(36, 255, 255, 255), Math.Max(1.5f, 120f / size)))
            g.DrawPath(pen, edge);
        return bmp;
    }

    static void Setup(Graphics g, int size)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        g.Clear(Color.Transparent);
        g.ScaleTransform(size / 120f, size / 120f);
    }

    static GraphicsPath Rounded(RectangleF r, float rad)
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

    /// <summary>An icon handle for the tray (or a window), drawn at exactly this size.</summary>
    public static Icon ToIcon(Bitmap bmp)
    {
        var h = bmp.GetHicon();
        using var tmp = Icon.FromHandle(h);
        var icon = (Icon)tmp.Clone();
        DestroyIcon(h);
        return icon;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr h);

    /// <summary>Writes a multi-size .ico (PNG entries) of the app tile.</summary>
    public static void WriteIco(string path)
    {
        int[] sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
        var pngs = sizes.Select(s => { using var b = App(s); using var ms = new MemoryStream(); b.Save(ms, ImageFormat.Png); return ms.ToArray(); }).ToArray();
        using var f = File.Create(path);
        using var w = new BinaryWriter(f);
        w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
            w.Write(pngs[i].Length); w.Write(offset);
            offset += pngs[i].Length;
        }
        foreach (var p in pngs) w.Write(p);
    }
}
