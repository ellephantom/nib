using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Nib.Input;

/// <summary>Presses keys in whatever window has focus, as if typed on a real keyboard (SendInput).</summary>
public static class KeySender
{
    public const ushort VK_B = 0x42, VK_E = 0x45, VK_Z = 0x5A;
    public const ushort VK_LCONTROL = 0xA2, VK_LSHIFT = 0xA0, VK_LMENU = 0xA4, VK_LWIN = 0x5B;
    /// <summary>An unassigned key, pressed before letting go of Alt so Windows doesn't open the app's menu bar.</summary>
    public const ushort VK_MASK = 0xE8;

    const uint INPUT_KEYBOARD = 1, KEYEVENTF_KEYUP = 0x2;

    [StructLayout(LayoutKind.Sequential)]
    struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    struct INPUT { [FieldOffset(0)] public uint type; [FieldOffset(8)] public KEYBDINPUT ki; }

    [DllImport("user32.dll", SetLastError = true)]
    static extern uint SendInput(uint count, INPUT[] inputs, int size);

    [DllImport("user32.dll")]
    static extern uint MapVirtualKey(uint code, uint mapType);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern short VkKeyScan(char ch);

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

    /// <summary>Press a key with modifiers (e.g. Ctrl+Shift+Z) as one quick combination.</summary>
    public static void Combo(bool ctrl, bool shift, bool alt, bool win, ushort vk)
    {
        var mods = new List<ushort>();
        if (ctrl) mods.Add(VK_LCONTROL);
        if (shift) mods.Add(VK_LSHIFT);
        if (alt) mods.Add(VK_LMENU);
        if (win) mods.Add(VK_LWIN);
        var seq = new List<INPUT>();
        seq.AddRange(mods.Select(m => Key(m, false)));
        seq.Add(Key(vk, false));
        seq.Add(Key(vk, true));
        for (int i = mods.Count - 1; i >= 0; i--) seq.Add(Key(mods[i], true));
        Send(seq.ToArray());
    }

    /// <summary>The key for a character on the current keyboard layout ("B" → the B key), or 0 if there's none.</summary>
    public static ushort VkFor(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        short r = VkKeyScan(char.ToLowerInvariant(text[0]));
        return r == -1 ? (ushort)0 : (ushort)(r & 0xFF);
    }
}
