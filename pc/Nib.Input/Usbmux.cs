using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security;
using System.Text;
using System.Xml;

namespace Nib.Input;

public sealed record UsbmuxDevice(int Id, string Serial, string ConnectionType);

public sealed class UsbmuxException(int code, string message) : Exception(message)
{
    public int Code { get; } = code;
}

/// <summary>
/// Client for Apple Mobile Device Service's usbmuxd on 127.0.0.1:27015 (plist protocol, version 1, message type 8).
/// "Listen" streams Attached/Detached events; "Connect" turns a fresh socket into a raw TCP tunnel to a port on the device.
/// </summary>
public static class Usbmux
{
    const int MuxPort = 27015;
    static int _tag;

    static async Task<Socket> OpenAsync(CancellationToken ct)
    {
        var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try { await s.ConnectAsync(new IPEndPoint(IPAddress.Loopback, MuxPort), ct); }
        catch { s.Dispose(); throw; }
        return s;
    }

    static string Plist(params (string key, object value)[] items)
    {
        var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n<plist version=\"1.0\"><dict>");
        foreach (var (k, v) in items)
        {
            sb.Append("<key>").Append(SecurityElement.Escape(k)).Append("</key>");
            sb.Append(v switch
            {
                int i => $"<integer>{i}</integer>",
                bool b => b ? "<true/>" : "<false/>",
                _ => $"<string>{SecurityElement.Escape(v.ToString())}</string>",
            });
        }
        return sb.Append("</dict></plist>\n").ToString();
    }

    static async Task SendAsync(Socket s, string plist, CancellationToken ct)
    {
        var body = Encoding.UTF8.GetBytes(plist);
        var msg = new byte[16 + body.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(msg.AsSpan(0), (uint)msg.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(msg.AsSpan(4), 1);   // version: plist
        BinaryPrimitives.WriteUInt32LittleEndian(msg.AsSpan(8), 8);   // message: plist
        BinaryPrimitives.WriteUInt32LittleEndian(msg.AsSpan(12), (uint)Interlocked.Increment(ref _tag));
        body.CopyTo(msg, 16);
        int sent = 0;
        while (sent < msg.Length) sent += await s.SendAsync(msg.AsMemory(sent), SocketFlags.None, ct);
    }

    static async Task ReadExactAsync(Socket s, Memory<byte> buf, CancellationToken ct)
    {
        int got = 0;
        while (got < buf.Length)
        {
            int n = await s.ReceiveAsync(buf[got..], SocketFlags.None, ct);
            if (n == 0) throw new IOException("usbmuxd closed the connection");
            got += n;
        }
    }

    static async Task<Dictionary<string, object>> ReadAsync(Socket s, CancellationToken ct)
    {
        var header = new byte[16];
        await ReadExactAsync(s, header, ct);
        int len = (int)BinaryPrimitives.ReadUInt32LittleEndian(header);
        if (len < 16 || len > 1 << 20) throw new IOException($"bad usbmuxd message length {len}");
        var body = new byte[len - 16];
        await ReadExactAsync(s, body, ct);
        return ParsePlist(body);
    }

    static Dictionary<string, object> ParsePlist(byte[] xml)
    {
        using var r = XmlReader.Create(new MemoryStream(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
        var doc = new XmlDocument { XmlResolver = null };
        doc.Load(r);
        var dict = doc.DocumentElement?["dict"] ?? throw new IOException("plist without dict");
        return (Dictionary<string, object>)Value(dict);
    }

    static object Value(XmlElement e) => e.Name switch
    {
        "dict" => Dict(e),
        "array" => e.ChildNodes.OfType<XmlElement>().Select(Value).ToList(),
        "integer" => long.Parse(e.InnerText),
        "true" => true,
        "false" => false,
        "real" => double.Parse(e.InnerText, System.Globalization.CultureInfo.InvariantCulture),
        "data" => Convert.FromBase64String(e.InnerText.Trim()),
        _ => e.InnerText,
    };

    static Dictionary<string, object> Dict(XmlElement e)
    {
        var d = new Dictionary<string, object>();
        var kids = e.ChildNodes.OfType<XmlElement>().ToList();
        for (int i = 0; i + 1 < kids.Count; i += 2) d[kids[i].InnerText] = Value(kids[i + 1]);
        return d;
    }

    static int Int(Dictionary<string, object> d, string key) => d.TryGetValue(key, out var v) && v is long l ? (int)l : -1;

    static UsbmuxDevice Device(Dictionary<string, object> msg)
    {
        var props = msg.TryGetValue("Properties", out var p) && p is Dictionary<string, object> pd ? pd : new();
        return new(Int(msg, "DeviceID"),
            props.TryGetValue("SerialNumber", out var sn) ? sn.ToString()! : "",
            props.TryGetValue("ConnectionType", out var ctype) ? ctype.ToString()! : "");
    }

    /// <summary>Streams (attached, device) events until cancelled or usbmuxd goes away. Already-attached devices come first.</summary>
    public static async IAsyncEnumerable<(bool attached, UsbmuxDevice device)> ListenAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        using var s = await OpenAsync(ct);
        await SendAsync(s, Plist(("MessageType", "Listen"), ("ClientVersionString", "nib"), ("ProgName", "Nib"), ("kLibUSBMuxVersion", 3)), ct);
        while (!ct.IsCancellationRequested)
        {
            var msg = await ReadAsync(s, ct);
            var type = msg.TryGetValue("MessageType", out var t) ? t.ToString() : "";
            if (type == "Result" && Int(msg, "Number") != 0) throw new UsbmuxException(Int(msg, "Number"), "usbmuxd refused Listen");
            if (type == "Attached") yield return (true, Device(msg));
            else if (type == "Detached") yield return (false, new UsbmuxDevice(Int(msg, "DeviceID"), "", ""));
        }
    }

    /// <summary>Opens a raw TCP tunnel to <paramref name="port"/> on the device. Code 3 = nothing listening there (app not open).</summary>
    public static async Task<Socket> ConnectAsync(int deviceId, ushort port, CancellationToken ct)
    {
        var s = await OpenAsync(ct);
        try
        {
            int netPort = (ushort)((port << 8) | (port >> 8));   // usbmuxd wants the port in network byte order
            await SendAsync(s, Plist(("MessageType", "Connect"), ("ClientVersionString", "nib"), ("ProgName", "Nib"),
                ("DeviceID", deviceId), ("PortNumber", netPort)), ct);
            var r = await ReadAsync(s, ct);
            int code = Int(r, "Number");
            if (code != 0) throw new UsbmuxException(code, code == 3 ? "connection refused (Nib not open on the iPad?)" : $"usbmuxd error {code}");
            s.NoDelay = true;
            return s;
        }
        catch { s.Dispose(); throw; }
    }
}
