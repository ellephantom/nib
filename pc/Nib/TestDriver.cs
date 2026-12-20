using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nib;

/// <summary>
/// Only with --test-driver: a loopback command channel for checking Nib without screen access.
/// Writes %LOCALAPPDATA%\Nib\test-driver.json with port, token and pid. One line per request: "TOKEN COMMAND [ARG]".
/// Commands: status, live, screenshot PATH, inject on|off, e2e DIR, keys DIR, quit.
/// </summary>
static class TestDriver
{
    static readonly JsonSerializerOptions Json = new() { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, Converters = { new JsonStringEnumConverter() } };

    public static string InfoPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Nib", "test-driver.json");

    public static void Start(TrayApp app, LinkStats stats, PenBridge bridge, Shortcuts shortcuts)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        Directory.CreateDirectory(Path.GetDirectoryName(InfoPath)!);
        File.WriteAllText(InfoPath, JsonSerializer.Serialize(new { port, token, pid = Environment.ProcessId }));
        Application.ApplicationExit += (_, _) => { try { File.Delete(InfoPath); } catch { } };

        _ = Task.Run(async () =>
        {
            while (true)
            {
                var client = await listener.AcceptTcpClientAsync();
                _ = Task.Run(() => Handle(client, token, app, stats, bridge, shortcuts));
            }
        });
    }

    static async Task Handle(TcpClient client, string token, TrayApp app, LinkStats stats, PenBridge bridge, Shortcuts shortcuts)
    {
        using (client)
        {
            var stream = client.GetStream();
            using var reader = new StreamReader(stream);
            using var writer = new StreamWriter(stream) { AutoFlush = true };
            var line = await reader.ReadLineAsync() ?? "";
            var parts = line.Split(' ', 3);
            if (parts.Length < 2 || !CryptographicOperations.FixedTimeEquals(
                    System.Text.Encoding.UTF8.GetBytes(parts[0]), System.Text.Encoding.UTF8.GetBytes(token)))
            {
                await writer.WriteLineAsync("{\"error\":\"bad token\"}");
                return;
            }
            string arg = parts.Length > 2 ? parts[2] : "";
            string reply;
            try
            {
                reply = parts[1] switch
                {
                    "status" => JsonSerializer.Serialize(stats.Snapshot(), Json),
                    "live" => Ui(app, () => { app.ShowLive(); return "{\"ok\":true}"; }),
                    "screenshot" => Ui(app, () =>
                    {
                        var f = app.ShowLive();
                        f.Refresh();
                        using var bmp = new Bitmap(f.Width, f.Height);
                        f.DrawToBitmap(bmp, new Rectangle(Point.Empty, f.Size));
                        bmp.Save(arg, System.Drawing.Imaging.ImageFormat.Png);
                        return JsonSerializer.Serialize(new { ok = true, path = arg });
                    }),
                    "inject" => SetInject(bridge, arg),
                    "keys" => KeysTest.Run(app, bridge, shortcuts, arg.Length > 0 ? arg : "test-output"),
                    "e2e" => E2ETest.Run(app, bridge, arg.Length > 0 ? arg : "test-output"),
                    "quit" => Ui(app, () => { app.ExitThread(); return "{\"ok\":true}"; }),
                    _ => "{\"error\":\"unknown command\"}",
                };
            }
            catch (Exception e) { reply = JsonSerializer.Serialize(new { error = e.Message }); }
            await writer.WriteLineAsync(reply);
        }
    }

    static string SetInject(PenBridge bridge, string arg)
    {
        if (arg is not ("on" or "off")) return "{\"error\":\"use: inject on|off\"}";
        bridge.Enabled = arg == "on";
        return JsonSerializer.Serialize(new { ok = true, penInput = bridge.Enabled });
    }

    static string Ui(TrayApp app, Func<string> f) => (string)app.Ui.Invoke(f);
}
