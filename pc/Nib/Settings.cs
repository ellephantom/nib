using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Nib;

/// <summary>What a Pencil gesture does.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ButtonAction { None, BrushEraser, Eyedropper, Undo, Redo, Custom }

/// <summary>A key with modifiers, e.g. Ctrl+Shift+S. Key is a Windows virtual-key code.</summary>
public sealed record KeyCombo(bool Ctrl, bool Shift, bool Alt, bool Win, ushort Key)
{
    public override string ToString()
    {
        var parts = new List<string>();
        if (Ctrl) parts.Add("Ctrl");
        if (Shift) parts.Add("Shift");
        if (Alt) parts.Add("Alt");
        if (Win) parts.Add("Win");
        parts.Add(KeyName(Key));
        return string.Join("+", parts);
    }

    public static string KeyName(ushort vk) => vk switch
    {
        >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x70 and <= 0x87 => "F" + (vk - 0x6F),
        0x20 => "Space", 0x0D => "Enter", 0x09 => "Tab", 0x1B => "Esc", 0x08 => "Backspace", 0x2E => "Delete",
        0xDB => "[", 0xDD => "]", 0xBC => ",", 0xBE => ".", 0xBF => "/", 0xBA => ";", 0xDE => "'", 0xBD => "-", 0xBB => "=",
        0x25 => "Left", 0x26 => "Up", 0x27 => "Right", 0x28 => "Down",
        _ => $"key {vk}",
    };
}

/// <summary>A part of the desktop, in screen pixels.</summary>
public sealed record RegionSetting(int X, int Y, int Width, int Height);

public sealed class NibSettings
{
    public bool PenInput { get; set; } = true;
    /// <summary>The monitor to draw on, by Windows device name (\\.\DISPLAY2); empty = the main monitor.</summary>
    public string Monitor { get; set; } = "";
    /// <summary>Draw on just this part of the desktop instead of a whole monitor.</summary>
    public RegionSetting? Region { get; set; }
    /// <summary>-1 soft (light touches give more) .. 0 as the Pencil reports .. +1 firm (press harder for full).</summary>
    public double Firmness { get; set; }
    public ButtonAction Squeeze { get; set; } = ButtonAction.BrushEraser;
    public ButtonAction DoubleTap { get; set; } = ButtonAction.Eyedropper;
    public KeyCombo? SqueezeKeys { get; set; }
    public KeyCombo? DoubleTapKeys { get; set; }
    public string BrushKey { get; set; } = "B";
    public string EraserKey { get; set; } = "E";
    /// <summary>Windows' own pen feedback: the cursor dot and tap ripples.</summary>
    public bool PenEffects { get; set; } = true;

    /// <summary>The pressure curve: firmness 0 leaves pressure as it is.</summary>
    public static float Curve(float pressure, double firmness) =>
        (float)Math.Pow(Math.Clamp(pressure, 0, 1), Math.Pow(2, Math.Clamp(firmness, -1, 1) * 1.3));

    public NibSettings Clone() => JsonSerializer.Deserialize<NibSettings>(JsonSerializer.Serialize(this, SettingsStore.Json), SettingsStore.Json)!;
}

/// <summary>Loads and saves settings as JSON, and tells everyone when they change.</summary>
public sealed class SettingsStore
{
    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    readonly object _lock = new();
    NibSettings _current;

    public string FilePath { get; }
    public event Action<NibSettings>? Changed;

    /// <summary>Your settings, or for the test copy a separate file that starts fresh every time.</summary>
    public static string DefaultPath(bool testCopy) => testCopy
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Nib", "test-settings.json")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Nib", "settings.json");

    public SettingsStore(string path, bool fresh = false)
    {
        FilePath = path;
        if (fresh) { try { File.Delete(path); } catch { } }
        _current = Load(path);
    }

    static NibSettings Load(string path)
    {
        try { return JsonSerializer.Deserialize<NibSettings>(File.ReadAllText(path), Json) ?? new(); }
        catch { return new(); }   // missing or damaged: start from defaults
    }

    /// <summary>A copy of the current settings (safe to read from any thread).</summary>
    public NibSettings Current { get { lock (_lock) return _current.Clone(); } }

    /// <summary>Copies the fields in a JSON object onto the settings (unknown fields are ignored) and tidies the values.</summary>
    public void Patch(JsonObject patch)
    {
        Update(s =>
        {
            var node = JsonSerializer.SerializeToNode(s, Json)!.AsObject();
            foreach (var (k, v) in patch)
                if (node.ContainsKey(k)) node[k] = v?.DeepClone();
            var merged = node.Deserialize<NibSettings>(Json);
            if (merged == null) return;
            foreach (var p in typeof(NibSettings).GetProperties()) p.SetValue(s, p.GetValue(merged));
            s.Firmness = Math.Clamp(s.Firmness, -1, 1);
            s.BrushKey = string.IsNullOrWhiteSpace(s.BrushKey) ? "B" : s.BrushKey.Trim()[..1].ToUpperInvariant();
            s.EraserKey = string.IsNullOrWhiteSpace(s.EraserKey) ? "E" : s.EraserKey.Trim()[..1].ToUpperInvariant();
        });
    }

    public void Update(Action<NibSettings> change)
    {
        NibSettings copy;
        lock (_lock)
        {
            change(_current);
            copy = _current.Clone();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(_current, Json));
                File.Move(tmp, FilePath, overwrite: true);
            }
            catch { /* keep running with the change even if it couldn't be saved */ }
        }
        Changed?.Invoke(copy);
    }
}
