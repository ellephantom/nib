namespace Nib.Input;

/// <summary>A rectangle in screen pixels.</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height);

/// <summary>A rectangle in 0..1 units of the iPad's drawing surface.</summary>
public readonly record struct UnitRect(float X, float Y, float Width, float Height);

/// <summary>
/// Maps the iPad surface onto one monitor with the proportions kept (Wacom's "force proportions"):
/// the iPad uses the largest centred band that has the monitor's shape, so circles stay round and every
/// screen pixel is reachable. Pencil positions outside the band stick to the nearest screen edge.
/// </summary>
public sealed class ScreenMap
{
    public PixelRect Screen { get; }
    public UnitRect Area { get; }

    public ScreenMap(float ipadWidth, float ipadHeight, PixelRect screen)
    {
        Screen = screen;
        float ipadAspect = ipadWidth / Math.Max(ipadHeight, 1);
        float screenAspect = screen.Width / (float)Math.Max(screen.Height, 1);
        if (screenAspect >= ipadAspect)
        {
            float h = ipadAspect / screenAspect;     // full width, part of the height
            Area = new UnitRect(0, (1 - h) / 2, 1, h);
        }
        else
        {
            float w = screenAspect / ipadAspect;     // full height, part of the width
            Area = new UnitRect((1 - w) / 2, 0, w, 1);
        }
    }

    /// <summary>iPad position (0..1) to a screen pixel.</summary>
    public (int X, int Y) ToScreen(float x, float y)
    {
        float u = Math.Clamp((x - Area.X) / Area.Width, 0, 1);
        float v = Math.Clamp((y - Area.Y) / Area.Height, 0, 1);
        int px = Screen.X + (int)MathF.Round(u * (Screen.Width - 1));
        int py = Screen.Y + (int)MathF.Round(v * (Screen.Height - 1));
        return (px, py);
    }

    /// <summary>Screen pixel to an iPad position (0..1); the inverse of <see cref="ToScreen"/>, for tests.</summary>
    public (float X, float Y) ToIPad(int px, int py)
    {
        float u = (px - Screen.X) / (float)Math.Max(Screen.Width - 1, 1);
        float v = (py - Screen.Y) / (float)Math.Max(Screen.Height - 1, 1);
        return (Area.X + u * Area.Width, Area.Y + v * Area.Height);
    }
}
