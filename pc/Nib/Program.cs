using Nib.Input;

namespace Nib;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        bool test = args.Contains("--test-driver");
        using var mutex = new Mutex(true, @"Local\Nib.Tray", out bool first);
        if (!first) return 3;   // Nib is already running (one copy at a time, since only one can talk to the iPad)

        ApplicationConfiguration.Initialize();
        using var link = new NibLink();
        var stats = new LinkStats(link);
        var app = new TrayApp(link, stats, test);
        if (test) TestDriver.Start(app, stats);
        link.Start();
        Application.Run(app);
        return 0;
    }
}
