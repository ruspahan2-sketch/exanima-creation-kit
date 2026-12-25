using System.Net;
using System.Net.Sockets;

namespace Eck.Core.Net;

/// <summary>Sends and receives packets (unreliable, unordered — like UDP).</summary>
public interface INetTransport : IDisposable
{
    IPEndPoint Local { get; }
    void Send(IPEndPoint to, byte[] data);
    bool TryReceive(out IPEndPoint from, out byte[] data);
    long BytesSent { get; }
    long BytesReceived { get; }
}

/// <summary>
/// A simulated network in one process: every packet is delayed by latency ± jitter, some are lost (seeded, so a run
/// repeats exactly). Time is the hub's own clock, moved by <see cref="Advance"/>.
/// </summary>
public sealed class LoopbackHub(double latencyMs, double jitterMs, double loss, int seed = 1)
{
    private readonly Dictionary<IPEndPoint, Endpoint> _ends = new();
    private readonly Random _random = new(seed);
    private int _next = 40000;

    public double LatencyMs { get; set; } = latencyMs;
    public double JitterMs { get; set; } = jitterMs;
    public double Loss { get; set; } = loss;
    public double Now { get; private set; }
    public long Sent { get; private set; }
    public long Lost { get; private set; }

    public void Advance(double seconds) => Now += seconds;

    public INetTransport Create()
    {
        var ep = new IPEndPoint(IPAddress.Loopback, _next++);
        var end = new Endpoint(this, ep);
        _ends[ep] = end;
        return end;
    }

    private void Deliver(IPEndPoint from, IPEndPoint to, byte[] data)
    {
        Sent++;
        if (_random.NextDouble() < Loss)
        {
            Lost++;
            return;
        }
        if (!_ends.TryGetValue(to, out var end))
            return;
        double delay = (LatencyMs + (_random.NextDouble() * 2 - 1) * JitterMs) / 1000.0;
        end.Queue.Add((Now + Math.Max(0, delay), from, data));
    }

    private sealed class Endpoint(LoopbackHub hub, IPEndPoint local) : INetTransport
    {
        public readonly List<(double At, IPEndPoint From, byte[] Data)> Queue = new();

        public IPEndPoint Local => local;
        public long BytesSent { get; private set; }
        public long BytesReceived { get; private set; }

        public void Send(IPEndPoint to, byte[] data)
        {
            BytesSent += data.Length + 28;   // + IPv4 and UDP headers
            hub.Deliver(local, to, data);
        }

        public bool TryReceive(out IPEndPoint from, out byte[] data)
        {
            int best = -1;
            for (int k = 0; k < Queue.Count; k++)
                if (Queue[k].At <= hub.Now && (best < 0 || Queue[k].At < Queue[best].At))
                    best = k;
            if (best < 0)
            {
                from = local;
                data = [];
                return false;
            }
            (_, from, data) = Queue[best];
            Queue.RemoveAt(best);
            BytesReceived += data.Length + 28;
            return true;
        }

        public void Dispose() => hub._ends.Remove(local);
    }
}

/// <summary>Real UDP (LAN or the internet with an open port). The kit's own checks bind only to 127.0.0.1.</summary>
public sealed class UdpTransport : INetTransport
{
    private readonly UdpClient _udp;

    public UdpTransport(IPEndPoint bind)
    {
        _udp = new UdpClient(bind);
        // a lost peer must not make Receive throw "connection reset" on Windows (ICMP port unreachable)
        if (OperatingSystem.IsWindows())
        {
            const int SioUdpConnreset = -1744830452;
            _udp.Client.IOControl(SioUdpConnreset, [0, 0, 0, 0], null);
        }
        Local = (IPEndPoint)_udp.Client.LocalEndPoint!;
    }

    public IPEndPoint Local { get; }
    public long BytesSent { get; private set; }
    public long BytesReceived { get; private set; }

    public void Send(IPEndPoint to, byte[] data)
    {
        BytesSent += data.Length + 28;
        _udp.Send(data, data.Length, to);
    }

    public bool TryReceive(out IPEndPoint from, out byte[] data)
    {
        from = Local;
        data = [];
        try
        {
            if (_udp.Available <= 0)
                return false;
            var ep = new IPEndPoint(IPAddress.Any, 0);
            data = _udp.Receive(ref ep);
            from = ep;
            BytesReceived += data.Length + 28;
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    public void Dispose() => _udp.Dispose();
}
