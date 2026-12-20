using System.Buffers.Binary;
using System.Diagnostics;
using System.Net.Sockets;

namespace Nib.Input;

// Mirrors ios/Nib/Packet.swift (the wire format is documented there).
public enum PenPhase : byte { Hover = 0, Down = 1, Move = 2, Up = 3, Cancel = 4, HoverExit = 5 }

public readonly record struct PenPacket(PenPhase Phase, bool Estimated, double Time, float X, float Y, float Pressure,
    float Altitude, float Azimuth, float Roll, float Z);

public readonly record struct ButtonPacket(byte Kind, byte Phase, float X, float Y, double Time)
{
    public const byte Squeeze = 1, DoubleTap = 2;
    public const byte Began = 0, Changed = 1, Ended = 2, Cancelled = 3;
}

public readonly record struct HelloPacket(byte Version, float Width, float Height, float Scale, float Fps);

public enum LinkState { NoService, NoIPad, NoApp, Connected }

/// <summary>
/// Keeps a wired connection to the Nib app on the iPad: watches usbmuxd for the iPad, opens the tunnel to port 47800,
/// parses packets, pings for round-trip time and clock offset, and reconnects on its own.
/// Events fire on a background thread, as soon as each packet arrives.
/// </summary>
public sealed class NibLink : IDisposable
{
    public const ushort DevicePort = 47800;

    public event Action<PenPacket>? Pen;
    public event Action<ButtonPacket>? Button;
    public event Action<HelloPacket>? Hello;
    public event Action<LinkState, string>? StateChanged;

    public LinkState State { get; private set; } = LinkState.NoService;
    public string StatusText { get; private set; } = "Starting";
    public HelloPacket? LastHello { get; private set; }
    public double RttMs { get; private set; } = double.NaN;
    public int Connections { get; private set; }

    /// <summary>iPad clock minus PC clock, in seconds, from the fastest recent ping.</summary>
    public double ClockOffset { get; private set; } = double.NaN;

    public static double PcNow => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    /// <summary>How long ago, in ms, something happened on the iPad at <paramref name="ipadTime"/>.</summary>
    public double AgeMs(double ipadTime) => double.IsNaN(ClockOffset) ? double.NaN : (PcNow - (ipadTime - ClockOffset)) * 1000;

    readonly CancellationTokenSource _cts = new();
    readonly Dictionary<int, UsbmuxDevice> _devices = new();
    readonly object _lock = new();
    readonly Queue<(double rtt, double offset)> _pings = new();
    Socket? _socket;
    double _lastPong;

    public void Start()
    {
        _ = Task.Run(() => WatchDevicesAsync(_cts.Token));
        _ = Task.Run(() => ConnectLoopAsync(_cts.Token));
    }

    void SetState(LinkState s, string text)
    {
        if (s == State && text == StatusText) return;
        State = s;
        StatusText = text;
        StateChanged?.Invoke(s, text);
    }

    async Task WatchDevicesAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await foreach (var (attached, dev) in Usbmux.ListenAsync(ct))
                    lock (_lock)
                    {
                        if (attached && dev.ConnectionType == "USB") _devices[dev.Id] = dev;
                        else if (!attached) _devices.Remove(dev.Id);
                    }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception)
            {
                lock (_lock) _devices.Clear();
                SetState(LinkState.NoService, "Apple Mobile Device Service isn't running");
            }
            try { await Task.Delay(2000, ct); } catch { return; }
        }
    }

    async Task ConnectLoopAsync(CancellationToken ct)
    {
        int failures = 0;
        while (!ct.IsCancellationRequested)
        {
            UsbmuxDevice? dev;
            lock (_lock) dev = _devices.Values.FirstOrDefault();
            if (dev == null)
            {
                if (State != LinkState.NoService) SetState(LinkState.NoIPad, "Plug in the iPad");
                failures = 0;
            }
            else
            {
                try
                {
                    var s = await Usbmux.ConnectAsync(dev.Id, DevicePort, ct);
                    failures = 0;
                    await RunSessionAsync(s, ct);
                    continue;
                }
                catch (OperationCanceledException) { return; }
                catch (UsbmuxException e) when (e.Code == 3)
                {
                    SetState(LinkState.NoApp, "iPad found. Open Nib on the iPad");
                }
                catch (Exception)
                {
                    failures++;
                    SetState(LinkState.NoApp, failures > 3 ? "iPad found. Unlock it and tap Trust if asked" : "iPad found. Connecting");
                }
            }
            try { await Task.Delay(500, ct); } catch { return; }
        }
    }

    async Task RunSessionAsync(Socket s, CancellationToken outer)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(outer);
        var ct = cts.Token;
        _socket = s;
        lock (_pings) _pings.Clear();
        ClockOffset = double.NaN;
        RttMs = double.NaN;
        _lastPong = PcNow;
        Connections++;
        SetState(LinkState.Connected, "Connected");
        var pinger = Task.Run(async () =>
        {
            try
            {
                for (int i = 0; !ct.IsCancellationRequested; i++)
                {
                    if (PcNow - _lastPong > 3) { cts.Cancel(); break; }   // iPad app asleep or gone
                    SendPing(s);
                    await Task.Delay(i < 10 ? 100 : 1000, ct);
                }
            }
            catch { }
        });
        try
        {
            var buf = new byte[64 * 1024];
            int have = 0;
            while (!ct.IsCancellationRequested)
            {
                int n = await s.ReceiveAsync(buf.AsMemory(have), SocketFlags.None, ct);
                if (n == 0) break;
                have += n;
                int used = Parse(buf.AsSpan(0, have));
                if (used > 0) { Buffer.BlockCopy(buf, used, buf, 0, have - used); have -= used; }
                if (have == buf.Length) have = 0;   // garbage; resync
            }
        }
        catch (OperationCanceledException) when (outer.IsCancellationRequested) { }
        catch (Exception) { }
        finally
        {
            cts.Cancel();
            _socket = null;
            s.Dispose();
            if (!outer.IsCancellationRequested) SetState(LinkState.NoApp, "Connection lost. Reconnecting");
        }
    }

    readonly object _sendLock = new();

    void SendPing(Socket s)
    {
        Span<byte> p = stackalloc byte[16];
        p.Clear();
        p[0] = 4;
        BinaryPrimitives.WriteDoubleLittleEndian(p[8..], PcNow);
        lock (_sendLock) s.Send(p);
    }

    /// <summary>Tells the iPad which part of its surface maps to the screen, so it can show it. False if not connected.</summary>
    public bool SendArea(UnitRect a)
    {
        var s = _socket;
        if (s == null) return false;
        Span<byte> p = stackalloc byte[20];
        p.Clear();
        p[0] = 6;
        BinaryPrimitives.WriteSingleLittleEndian(p[4..], a.X);
        BinaryPrimitives.WriteSingleLittleEndian(p[8..], a.Y);
        BinaryPrimitives.WriteSingleLittleEndian(p[12..], a.Width);
        BinaryPrimitives.WriteSingleLittleEndian(p[16..], a.Height);
        try { lock (_sendLock) s.Send(p); return true; }
        catch { return false; }
    }

    static int Size(byte type) => type switch { 1 => 40, 2 => 20, 3 => 20, 5 => 24, _ => -1 };

    int Parse(ReadOnlySpan<byte> b)
    {
        int at = 0;
        while (at < b.Length)
        {
            int size = Size(b[at]);
            if (size < 0) return b.Length;   // unknown type: drop the rest and resync on the next read
            if (b.Length - at < size) break;
            var p = b.Slice(at, size);
            switch (p[0])
            {
                case 1:
                    Pen?.Invoke(new PenPacket((PenPhase)p[1], (BinaryPrimitives.ReadUInt16LittleEndian(p[2..]) & 1) != 0,
                        BinaryPrimitives.ReadDoubleLittleEndian(p[4..]),
                        F(p, 12), F(p, 16), F(p, 20), F(p, 24), F(p, 28), F(p, 32), F(p, 36)));
                    break;
                case 2:
                    Button?.Invoke(new ButtonPacket(p[1], p[2], F(p, 4), F(p, 8), BinaryPrimitives.ReadDoubleLittleEndian(p[12..])));
                    break;
                case 3:
                    var h = new HelloPacket(p[1], F(p, 4), F(p, 8), F(p, 12), F(p, 16));
                    LastHello = h;
                    Hello?.Invoke(h);
                    break;
                case 5:
                    OnPong(BinaryPrimitives.ReadDoubleLittleEndian(p[8..]), BinaryPrimitives.ReadDoubleLittleEndian(p[16..]));
                    break;
            }
            at += size;
        }
        return at;
    }

    static float F(ReadOnlySpan<byte> p, int at) => BinaryPrimitives.ReadSingleLittleEndian(p[at..]);

    void OnPong(double pcSent, double ipadTime)
    {
        double now = PcNow, rtt = now - pcSent;
        _lastPong = now;
        double offset = ipadTime - (pcSent + rtt / 2);
        lock (_pings)
        {
            _pings.Enqueue((rtt, offset));
            while (_pings.Count > 30) _pings.Dequeue();
            var best = _pings.MinBy(x => x.rtt);
            ClockOffset = best.offset;
        }
        RttMs = rtt * 1000;
    }

    public void Dispose()
    {
        _cts.Cancel();
        _socket?.Dispose();
    }
}
