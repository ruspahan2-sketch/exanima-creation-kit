using System.Numerics;

namespace Eck.Core.Net;

/// <summary>How a prototype run is set up (latency in ms, loss 0…1).</summary>
public sealed record NetRunOptions(
    int Clients = 2, double Seconds = 20, double LatencyMs = 100, double JitterMs = 20, double Loss = 0.05,
    bool Predict = true, bool Interpolate = true, double Delay = 0.1, int Seed = 1, double IdleTail = 2);

/// <summary>What a run measured (metres, bytes per second).</summary>
/// <param name="RemoteMean">How far a client's picture of another player is from the server's state at the time it shows (mean).</param>
/// <param name="RemoteMax">The same, the worst.</param>
/// <param name="Corrections">Own-character corrections above 1 cm (prediction disagreed with the server), all clients.</param>
/// <param name="MaxCorrection">The largest own correction.</param>
/// <param name="EventsSame">Every client got every server event once, in order.</param>
/// <param name="Converged">After the idle tail every client shows the players, the door and the barrel where the server has them (≤ 1 cm).</param>
public sealed record NetRunReport(
    int Clients, int Ticks, double RemoteMean, double RemoteMax, int Corrections, float MaxCorrection, int ServerEvents,
    bool EventsSame, bool Converged, double FinalError, int DoorToggles, double DownBytesPerSecond, double UpBytesPerSecond,
    double Rtt, int Snapshots, int StaleSnapshots, long PacketsSent, long PacketsLost, int SkippedInputs, double RemoteLag,
    int BlowsSeen = 0, int BlowsConfirmed = 0, int BlowsUnexpected = 0, int HashMismatches = 0)
{
    /// <summary>The share of hits a player saw on its screen that the server counted (1 — all).</summary>
    public double BlowAgreement => BlowsSeen == 0 ? 1 : BlowsConfirmed / (double)BlowsSeen;

    public string Summary =>
        $"клиентов {Clients}, тиков {Ticks}; чужой персонаж: среднее отклонение {RemoteMean * 100:0.#} см, наибольшее {RemoteMax * 100:0.#} см, " +
        $"отстаёт от сервера в среднем на {RemoteLag * 100:0.#} см; " +
        $"исправлений своего {Corrections} (наибольшее {MaxCorrection * 100:0.#} см); событий {ServerEvents} ({(EventsSame ? "у всех те же, по разу, по порядку" : "РАСХОДЯТСЯ")}); " +
        $"дверь переключалась {DoorToggles} раз; в конце {(Converged ? "всё сошлось" : "НЕ сошлось")} ({FinalError * 1000:0.#} мм); " +
        $"трафик к клиенту {DownBytesPerSecond / 1024:0.#} КБ/с, от клиента {UpBytesPerSecond / 1024:0.#} КБ/с; RTT {Rtt * 1000:0} мс; " +
        $"пакетов {PacketsSent}, потеряно {PacketsLost}; снимков {Snapshots}, устаревших {StaleSnapshots}, не сошлась сумма {HashMismatches}; пропущено команд {SkippedInputs}; " +
        $"попаданий на экране игроков {BlowsSeen}, из них сервер засчитал {BlowsConfirmed}, лишних у сервера {BlowsUnexpected}";
}

/// <summary>
/// The prototype in one process (spec §16, «проверка синхронизации двух персонажей»): a server and N clients on a
/// simulated network; the clients are driven by bots (the first walks to the door, opens it, goes through, closes it;
/// the others walk round the room). <see cref="Step"/> is one tick for the editor's window, <see cref="Run"/> a whole
/// measured run for checks and the CLI.
/// </summary>
public sealed class NetSession : IDisposable
{
    private readonly LoopbackHub _hub;
    private readonly List<NetBot> _bots = new();
    // running sums, not lists: the editor's window may run for hours
    private double _errorSum, _lagSum, _remoteMax;
    private long _errorCount, _lagCount;
    // what each blow hit on its player's screen: (place, command) → targets
    private readonly Dictionary<(int Slot, uint Sequence), List<uint>> _seen = new();
    private readonly byte[] _lastButtons = new byte[8];

    public NetSession(NetRunOptions o)
    {
        Options = o;
        _hub = new LoopbackHub(o.LatencyMs, o.JitterMs, o.Loss, o.Seed);
        Server = new NetServer(_hub.Create());
        for (int k = 0; k < o.Clients; k++)
        {
            Clients.Add(new NetClient(_hub.Create(), Server.Transport.Local, $"Игрок {k + 1}", o.Predict, o.Interpolate, o.Delay, o.Seed * 31 + k, wantedSlot: k));
            _bots.Add(new NetBot(k));
        }
    }

    public NetRunOptions Options { get; }
    public LoopbackHub Network => _hub;
    public NetServer Server { get; }
    public List<NetClient> Clients { get; } = new();
    public double Time => _hub.Now;
    public int Ticks { get; private set; }

    /// <summary>Bots drive the clients; false — the client stands still (the window's keyboard can drive client 0 instead).</summary>
    public bool BotsOn { get; set; } = true;

    /// <summary>Client 0 is driven by this when set (the window's keyboard).</summary>
    public Func<NetInput>? Manual { get; set; }

    public double RemoteMean => _errorCount == 0 ? 0 : _errorSum / _errorCount;
    public double RemoteMax => _remoteMax;

    /// <summary>One tick of everything: the network clock, the server, every client.</summary>
    public void Step()
    {
        double dt = 1.0 / Server.TickRate;
        _hub.Advance(dt);
        Server.Step(_hub.Now);
        for (int k = 0; k < Clients.Count; k++)
        {
            var c = Clients[k];
            var input = k == 0 && Manual != null ? Manual() : BotsOn ? _bots[k].Next(c, _hub.Now) : default;
            c.Step(_hub.Now, input);
            if (c.Connected && (input.Buttons & NetInput.Attack) != 0 && (_lastButtons[k] & NetInput.Attack) == 0)
                _seen[(c.Slot, c.Sequence & 0xFFFFFF)] = c.SeenInReach();
            _lastButtons[k] = input.Buttons;
        }
        Ticks++;
        if (_hub.Now > 2)
            Measure();
    }

    private void Measure()
    {
        foreach (var c in Clients.Where(c => c.Connected))
        {
            foreach (var other in Clients.Where(o => o != c && o.Connected))
            {
                if (c.View(other.PlayerId) is not { } seen || Server.StateAt(other.PlayerId, c.RenderTime) is not { } truth)
                    continue;
                double e = Vector3.Distance(seen.Position, truth.Position);
                _errorSum += e;
                _errorCount++;
                _remoteMax = Math.Max(_remoteMax, e);
                if (Server.Entities().FirstOrDefault(x => x.NetId == other.PlayerId) is { NetId: not 0 } now)
                {
                    _lagSum += Vector3.Distance(seen.Position, now.Position);
                    _lagCount++;
                }
            }
        }
    }

    /// <summary>A whole run: bots for <see cref="NetRunOptions.Seconds"/>, then everyone stands for the idle tail, then the comparison.</summary>
    public static NetRunReport Run(NetRunOptions o)
    {
        using var s = new NetSession(o);
        int ticks = (int)(o.Seconds * s.Server.TickRate);
        for (int t = 0; t < ticks; t++)
            s.Step();
        s.BotsOn = false;
        int idle = (int)(o.IdleTail * s.Server.TickRate);
        // the idle tail checks the end state only: its measurements are not counted
        var kept = (s._errorSum, s._errorCount, s._lagSum, s._lagCount, s._remoteMax);
        for (int t = 0; t < idle; t++)
            s.Step();
        (s._errorSum, s._errorCount, s._lagSum, s._lagCount, s._remoteMax) = kept;
        return s.Report();
    }

    public NetRunReport Report()
    {
        var server = Server.Entities().ToDictionary(e => e.NetId);
        double final = 0;
        foreach (var c in Clients)
        {
            foreach (var e in server.Values.Where(e => e.Kind is NetKind.Player or NetKind.Door or NetKind.PhysicsObject))
            {
                var seen = c.View(e.NetId);
                final = Math.Max(final, seen is { } v ? Vector3.Distance(v.Position, e.Position) + (v.State != e.State && e.Kind == NetKind.Door ? 1 : 0) : 1);
            }
        }
        var events = Server.Events.ToList();
        // a client gets the events from the moment it joined; compare the common tail
        bool same = Clients.All(c => c.ReceivedEvents.Count > 0 &&
                                     c.ReceivedEvents.SequenceEqual(events.Skip((int)c.ReceivedEvents[0].Sequence - 1)));
        double seconds = Math.Max(Time, 1e-6);
        // blows: what the players saw against what the server counted (by place and command number)
        var counted = Server.Events.Where(e => e.Kind == NetEvents.Hit)
            .Select(e => ((int)(e.Value >> 24), e.Value & 0xFFFFFF, e.NetId)).ToHashSet();
        int seenHits = _seen.Sum(x => x.Value.Count);
        int confirmed = _seen.Sum(x => x.Value.Count(id => counted.Contains((x.Key.Slot, x.Key.Sequence, id))));
        int unexpected = counted.Count(h => _seen.TryGetValue((h.Item1, h.Item2), out var ids) ? !ids.Contains(h.Item3) : Clients.Any(c => c.Slot == h.Item1));
        return new NetRunReport(
            Clients.Count, Ticks, RemoteMean, RemoteMax, Clients.Sum(c => c.Corrections), Clients.Count == 0 ? 0 : Clients.Max(c => c.MaxCorrection),
            events.Count, same, final <= 0.01, final, events.Count(e => e.Kind is NetEvents.DoorOpened or NetEvents.DoorClosed),
            Clients.Count == 0 ? 0 : Clients.Average(c => c.Transport.BytesReceived) / seconds,
            Clients.Count == 0 ? 0 : Clients.Average(c => c.Transport.BytesSent) / seconds,
            Clients.Count == 0 ? 0 : Clients.Average(c => c.Rtt), Clients.Sum(c => c.Snapshots), Clients.Sum(c => c.StaleSnapshots),
            _hub.Sent, _hub.Lost, Server.SkippedInputs, _lagCount == 0 ? 0 : _lagSum / _lagCount,
            seenHits, confirmed, unexpected, Clients.Sum(c => c.HashMismatches));
    }

    public void Dispose()
    {
        foreach (var c in Clients)
            c.Dispose();
        Server.Dispose();
    }
}

/// <summary>
/// A bot that plays a client by steering its own (predicted) character through way-points. Bot 0 goes to the
/// door, presses «use», walks through, turns round and closes it; the others walk round the pillars.
/// </summary>
public sealed class NetBot(int index)
{
    private static readonly Vector2[] DoorRoute =
        [new(0, 0.9f), new(0, 0.9f), new(0, 4.5f), new(0, 3.1f), new(0, 3.1f), new(-3, 7), new(3, 7), new(0, 3.2f), new(0, 3.2f), new(0, 0.5f), new(0, 0.8f), new(3, -3), new(-3, -3)];
    private static readonly bool[] DoorUse = [false, true, false, false, true, false, false, false, true, false, true, false, false];
    private static readonly Vector2[] Loop = [new(-7, -7), new(7, -7), new(7, -1), new(-7, -1)];
    private int _at;
    private int _wait;
    private int _cool;

    public NetInput Next(NetClient c, double now)
    {
        if (!c.Connected)
            return default;
        var move = Walk(c, now);
        // a blow at whatever is in reach on its own screen, at most every 2/3 s
        if (--_cool <= 0 && c.SeenInReach().Count > 0)
        {
            _cool = 20;
            return move with { Buttons = (byte)(move.Buttons | NetInput.Attack) };
        }
        return move;
    }

    private NetInput Walk(NetClient c, double now)
    {
        var route = index == 0 ? DoorRoute : Loop;
        var target = route[_at % route.Length];
        var body = c.Predicted;
        var to = target - body.Position;
        bool use = index == 0 && DoorUse[_at % DoorUse.Length];
        if (to.Length() < 0.35f || _wait > 0)
        {
            // at a way-point: a «use» stop holds the button for a few ticks, then goes on
            if (use && _wait == 0)
                _wait = 6;
            if (_wait > 0 && --_wait > 0)
                return new NetInput(0, 0, 0, 0, _wait > 3 ? NetInput.Use : (byte)0);
            _at++;
            return default;
        }
        float want = MathF.Atan2(to.X, to.Y);
        float turn = MathF.IEEERemainder(want - body.Yaw, MathF.Tau);
        sbyte turnInput = (sbyte)Math.Clamp(turn * 160, -127, 127);
        sbyte forward = (sbyte)(MathF.Abs(turn) < 0.6f ? Math.Min(127, 30 + to.Length() * 60) : 0);
        byte run = index > 0 && (now % 10) > 6 ? NetInput.Run : (byte)0;
        return new NetInput(0, forward, 0, turnInput, run);
    }
}
