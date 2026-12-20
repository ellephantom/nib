using Nib.Input;
using LinkState = Nib.Input.LinkState;

namespace Nib;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length >= 2 && args[0] == "--write-icon") return WriteIcon(args[1], args.Length >= 3 ? args[2] : null);
        bool test = args.Contains("--test-driver");
        // --offline (test copy only): no iPad link and no single-copy check, so it can run beside your own Nib
        bool offline = test && args.Contains("--offline");
        using var mutex = new Mutex(!offline, offline ? @"Local\Nib.TrayOffline" : @"Local\Nib.Tray", out bool first);
        if (!first && !offline) return 3;   // Nib is already running (one copy at a time, since only one can talk to the iPad)

        ApplicationConfiguration.Initialize();
        using var link = new NibLink();
        // The test copy uses its own settings file, fresh every start, so it never changes yours,
        // and it starts with pen input off, so it never draws into the real desktop unless asked to.
        var store = new SettingsStore(SettingsStore.DefaultPath(test), fresh: test);
        if (test) store.Update(s => s.PenInput = false);
        using var bridge = new PenBridge(link, store);
        using var shortcuts = new Shortcuts(link, bridge, store);
        var stats = new LinkStats(link, bridge, shortcuts);
        var app = new TrayApp(link, stats, bridge, store, test);
        if (test) TestDriver.Start(app, stats, bridge, shortcuts, store);
        if (!offline) link.Start();
        Application.Run(app);
        return 0;
    }

    /// <summary>Build helper: writes the app's .ico, plus preview PNGs to check the drawing.</summary>
    static int WriteIcon(string ico, string? previewDir)
    {
        IconArt.WriteIco(ico);
        if (previewDir != null)
        {
            Directory.CreateDirectory(previewDir);
            foreach (var s in new[] { 256, 64, 32, 16 }) { using var b = IconArt.App(s); b.Save(Path.Combine(previewDir, $"app-{s}.png")); }
            foreach (var light in new[] { false, true })
                foreach (var st in Enum.GetValues<LinkState>())
                    foreach (var s in new[] { 64, 24, 20, 16 })
                    {
                        using var b = IconArt.Tray(s, IconArt.TrayColor(st, light));
                        b.Save(Path.Combine(previewDir, $"tray-{(light ? "light" : "dark")}-{st}-{s}.png"));
                    }
        }
        return 0;
    }
}
