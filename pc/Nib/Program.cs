using Nib.Input;

namespace Nib;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        bool test = args.Contains("--test-driver");
        // --offline (test copy only): no iPad link and no single-copy check, so it can run beside your own Nib
        bool offline = test && args.Contains("--offline");
        using var mutex = new Mutex(!offline, offline ? @"Local\Nib.TrayOffline" : @"Local\Nib.Tray", out bool first);
        if (!first && !offline) return 3;   // Nib is already running (one copy at a time, since only one can talk to the iPad)

        ApplicationConfiguration.Initialize();
        using var link = new NibLink();
        // The test copy starts with pen input off, so it never draws into the real desktop unless asked to.
        using var bridge = new PenBridge(link, enabled: !test);
        using var shortcuts = new Shortcuts(link, bridge);
        var stats = new LinkStats(link, bridge, shortcuts);
        var app = new TrayApp(link, stats, bridge, test);
        if (test) TestDriver.Start(app, stats, bridge, shortcuts);
        if (!offline) link.Start();
        Application.Run(app);
        return 0;
    }
}
