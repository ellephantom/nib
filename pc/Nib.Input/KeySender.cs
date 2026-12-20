using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Nib.Input;

/// <summary>Presses keys in whatever window has focus, as if typed on a real keyboard (SendInput).</summary>
public static class KeySender
{
    public const ushort VK_B = 0x42, VK_E = 0x45, VK_LMENU = 0xA4;
    /// <summary>An unassigned key, pressed before letting go of Alt so Windows doesn't open the app's menu bar.</summary>
    public const ushort VK_MASK = 0xE8;

    const uint INPUT_KEYBOARD = 1, KEYEVENTF_EXTENDEDKEY = 0x1, KEYEVENTF_KEYUP = 0x2;

    [StructLayout(LayoutKind.Sequential)]
    struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    struct INPUT { [FieldOffset(0)] public uint type; [FieldOffset(8)] public KEYBDINPUT ki; }

    [DllImport("user32.dll", SetLastError = true)]
    static extern uint SendInput(uint count, INPUT[] inputs, int size);

    [DllImport("user32.dll")]
    static extern uint MapVirtualKey(uint code, uint mapType);

    static INPUT Key(ushort vk, bool up) => new()
    {
        type = INPUT_KEYBOARD,
        ki = new KEYBDINPUT { wVk = vk, wScan = (ushort)MapVirtualKey(vk, 0), dwFlags = up ? KEYEVENTF_KEYUP : 0 },
    };

    static void Send(params INPUT[] inputs)
    {
        if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>()) != inputs.Length) throw new Win32Exception();
    }

    /// <summary>Press and release one key.</summary>
    public static void Tap(ushort vk) => Send(Key(vk, false), Key(vk, true));

    public static void Down(ushort vk) => Send(Key(vk, false));

    public static void Up(ushort vk) => Send(Key(vk, true));

    /// <summary>Let go of Alt without the app's menu bar popping up.</summary>
    public static void ReleaseAlt() => Send(Key(VK_MASK, false), Key(VK_MASK, true), Key(VK_LMENU, true));
}
