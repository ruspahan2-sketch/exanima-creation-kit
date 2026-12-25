using System.Net;
using System.Numerics;

namespace Eck.Core.Net;

/// <summary>
/// The authoritative server of the prototype (spec §16.2): it owns the world — positions of the players (moved only
/// by their commands, each applied once, in order), collisions, the door, the barrel, the creatures — and sends every
/// client a snapshot each tick plus the events it has not acknowledged yet.
/// </summary>
public sealed class NetServer : IDisposable
{
    public const int DefaultTickRate = 30;

    /// <summary>A lost command is given up after this many ticks of waiting (the client's redundancy covers 8 losses in a row).</summary>
    public const int GiveUpTicks = 10;

    /// <summary>A player who sent nothing for this long is dropped.</summary>
    public const double TimeoutSeconds = 5;

    private sealed class Peer
    {
        public required IPEndPoint Address;
        public required ushort Slot;
        public required uint Id;
        public required string Name;
        public NetBody Body;
        public readonly SortedDictionary<uint, NetInput> Queue = new();
        public uint LastInput;
        public uint AckEvent;
        public byte LastButtons;
        public double LastHeard;
        public int Waiting;
    }

    private readonly INetTransport _transport;
    private readonly List<Peer> _peers = new();
    private readonly List<NetEvent> _events = new();
    private readonly Dictionary<uint, List<(uint Tick, NetEntity State)>> _history = new();

    public NetServer(INetTransport transport, int maxPlayers = 4, int tickRate = DefaultTickRate)
    {
        _transport = transport;
        MaxPlayers = maxPlayers;
        TickRate = tickRate;
    }

    public int MaxPlayers { get; }
    public int TickRate { get; }
    public float Dt => 1f / TickRate;
    public NetWorld World { get; } = new();
    public uint Tick { get; private set; }
    public IReadOnlyList<NetEvent> Events => _events;
    public INetTransport Transport => _transport;
    public int SkippedInputs { get; private set; }

    /// <summary>Lag compensation: a blow is checked against the targets where the attacker saw them (the server's
    /// history at the client's view time, at most <see cref="MaxRewind"/> back); off — where they are now.</summary>
    public bool LagCompensation { get; set; } = true;
    public const double MaxRewind = 0.5;
    public int Attacks { get; private set; }
    public int Hits { get; private set; }
    public IReadOnlyList<(uint Id, string Name, IPEndPoint Address)> Players => _peers.Select(p => (p.Id, p.Name, p.Address)).ToList();

    /// <summary>All entities as the server has them now.</summary>
    public List<NetEntity> Entities() =>
    [
        .. _peers.Select(p => new NetEntity(p.Id, p.Body.Position3, p.Body.Yaw, p.Body.Velocity3, p.LastButtons)),
        .. World.WorldEntities(),
    ];

    /// <summary>One server tick: take the packets, apply the commands, move the server's bodies, send snapshots.</summary>
    public void Step(double now)
    {
        while (_transport.TryReceive(out var from, out var data))
        {
            if (NetProtocol.Read(data) is { } m)
                Handle(from, m, now);
        }
        foreach (var p in _peers.Where(p => now - p.LastHeard > TimeoutSeconds).ToList())
            Leave(p);

        foreach (var p in _peers)
        {
            int applied = 0;
            while (applied < 3)
            {
                if (p.Queue.TryGetValue(p.LastInput + 1, out var input))
                {
                    p.Queue.Remove(input.Sequence);
                    Apply(p, input);
                    applied++;
                    p.Waiting = 0;
                    continue;
                }
                if (p.Queue.Count > 0 && ++p.Waiting > GiveUpTicks)
                {
                    // the command is lost for good: go on from the next one the server has
                    uint next = p.Queue.Keys.First();
                    SkippedInputs += (int)(next - p.LastInput - 1);
                    p.LastInput = next - 1;
                    p.Waiting = 0;
                    continue;
                }
                break;
            }
        }
        World.StepServerBodies(Dt, _peers.Select(p => p.Body));
        Tick++;

        var entities = Entities();
        foreach (var e in entities)
        {
            if (!_history.TryGetValue(e.NetId, out var list))
                _history[e.NetId] = list = new();
            list.Add((Tick, e));
            if (list.Count > TickRate * 12)
                list.RemoveAt(0);
        }
        uint hash = NetWorld.Hash(entities);
        foreach (var p in _peers)
        {
            var pending = _events.Where(e => e.Sequence > p.AckEvent).Take(NetProtocol.MaxEventsPerPacket).ToList();
            _transport.Send(p.Address, NetProtocol.Snapshot(Tick, p.LastInput, hash, entities, pending));
        }
    }

    private void Handle(IPEndPoint from, NetMessage m, double now)
    {
        var peer = _peers.FirstOrDefault(p => p.Address.Equals(from));
        switch (m.Kind)
        {
            case NetMessageKind.Hello:
                if (peer == null)
                {
                    if (_peers.Count >= MaxPlayers)
                        return;
                    // the asked-for place if it is free (a player's own after a reconnect), else the first free one
                    ushort slot = m.WantedSlot < MaxPlayers && _peers.All(p => p.Slot != m.WantedSlot)
                        ? m.WantedSlot
                        : Enumerable.Range(0, MaxPlayers).Select(i => (ushort)i).First(i => _peers.All(p => p.Slot != i));
                    peer = new Peer
                    {
                        Address = from, Slot = slot, Id = NetEntity.Id(NetKind.Player, slot), Name = m.Name, Body = NetWorld.Spawn(slot), LastHeard = now,
                    };
                    _peers.Add(peer);
                    AddEvent(peer.Id, NetEvents.PlayerJoined, slot);
                }
                peer.LastHeard = now;
                _transport.Send(from, NetProtocol.Welcome(peer.Slot, peer.Id, (ushort)TickRate, Tick, NetWorld.WorldId));
                break;
            case NetMessageKind.Input when peer != null:
                peer.LastHeard = now;
                peer.AckEvent = Math.Max(peer.AckEvent, m.AckEvent);
                foreach (var i in m.Inputs)
                    if (i.Sequence > peer.LastInput)
                        peer.Queue.TryAdd(i.Sequence, i);
                break;
            case NetMessageKind.Bye when peer != null:
                Leave(peer);
                break;
        }
    }

    private void Apply(Peer p, NetInput input)
    {
        p.Body = NetWorld.Step(p.Body, input, Dt, World.DoorOpen);
        if ((input.Buttons & NetInput.Attack) != 0 && (p.LastButtons & NetInput.Attack) == 0)
            Blow(p, input.ViewTime, input.Sequence);
        bool pressed = (input.Buttons & NetInput.Use) != 0 && (p.LastButtons & NetInput.Use) == 0;
        if (pressed && NetWorld.NearDoor(p.Body.Position))
        {
            World.DoorOpen = !World.DoorOpen;
            AddEvent(NetWorld.DoorId, World.DoorOpen ? NetEvents.DoorOpened : NetEvents.DoorClosed, p.Slot);
        }
        p.LastButtons = input.Buttons;
        p.LastInput = input.Sequence;
    }

    /// <summary>A blow: every other player and creature in reach — at the attacker's view time with lag compensation,
    /// as they are now without — gets a «hit» event.</summary>
    private void Blow(Peer p, float viewTime, uint sequence)
    {
        Attacks++;
        double now = Tick / (double)TickRate;
        double at = Math.Clamp(viewTime, now - MaxRewind, now);
        var targets = _peers.Where(q => q != p).Select(q => (q.Id, q.Body.Position))
            .Concat(World.Creatures.Select((c, k) => (NetEntity.Id(NetKind.Creature, k), c.Position)));
        foreach (var (id, current) in targets)
        {
            var where = current;
            if (LagCompensation && StateAt(id, at) is { } past)
                where = new Vector2(past.Position.X, past.Position.Z);
            if (NetWorld.InReach(p.Body, where))
            {
                Hits++;
                AddEvent(id, NetEvents.Hit, ((uint)p.Slot << 24) | (sequence & 0xFFFFFF));
            }
        }
    }

    private void AddEvent(uint id, ushort kind, uint value) => _events.Add(new NetEvent((uint)_events.Count + 1, id, kind, value));

    private void Leave(Peer p)
    {
        _peers.Remove(p);
        AddEvent(p.Id, NetEvents.PlayerLeft, p.Slot);
    }

    /// <summary>The server's state of an entity at a time (ticks / tick rate), between its ticks; null — not known.</summary>
    public NetEntity? StateAt(uint id, double time)
    {
        if (!_history.TryGetValue(id, out var list) || list.Count == 0)
            return null;
        double tick = time * TickRate;
        if (tick <= list[0].Tick)
            return list[0].State;
        for (int k = 1; k < list.Count; k++)
        {
            if (list[k].Tick >= tick)
            {
                var (t0, a) = list[k - 1];
                var (t1, b) = list[k];
                float f = (float)((tick - t0) / Math.Max(1, t1 - t0));
                return NetClient.Lerp(a, b, f);
            }
        }
        return list[^1].State;
    }

    public void Dispose() => _transport.Dispose();
}

/// <summary>
/// A client of the prototype: it sends its commands (each packet repeats the unacknowledged ones), predicts its own
/// character with the server's step and corrects it when a snapshot says otherwise (reconciliation), and shows the
/// others between the two snapshots around "now − delay" (interpolation). Events are applied once, in order.
/// </summary>
public sealed class NetClient : IDisposable
{
    private readonly INetTransport _transport;
    private readonly IPEndPoint _server;
    private readonly List<NetInput> _pending = new();
    private readonly Dictionary<uint, List<(uint Tick, NetEntity State)>> _buffer = new();
    private readonly Dictionary<uint, double> _sentAt = new();
    private readonly List<NetEvent> _events = new();
    private readonly uint _token;
    private uint _sequence, _lastTick, _ackEvent;
    private double _helloAt = double.MinValue, _clock;
    private bool _clockSet;

    public NetClient(INetTransport transport, IPEndPoint server, string name, bool predict = true, bool interpolate = true, double delay = 0.1, int seed = 0,
                     int wantedSlot = -1)
    {
        WantedSlot = wantedSlot;
        _transport = transport;
        _server = server;
        Name = name;
        Predict = predict;
        Interpolate = interpolate;
        Delay = delay;
        _token = (uint)new Random(seed).Next();
    }

    public string Name { get; }
    /// <summary>The place asked for in Hello (−1 — any); the server gives it when it is free.</summary>
    public int WantedSlot { get; }
    public bool Predict { get; set; }
    public bool Interpolate { get; set; }
    public double Delay { get; set; }
    public bool Connected { get; private set; }
    public ushort Slot { get; private set; }
    public uint PlayerId { get; private set; }
    public int TickRate { get; private set; } = NetServer.DefaultTickRate;
    public float Dt => 1f / TickRate;
    public NetBody Predicted { get; private set; }
    public NetEntity? Authoritative { get; private set; }
    public bool DoorOpen { get; private set; }
    public IReadOnlyList<NetEvent> ReceivedEvents => _events;
    public INetTransport Transport => _transport;

    // what the checks and the window show
    public int Snapshots { get; private set; }
    public int StaleSnapshots { get; private set; }
    public int Corrections { get; private set; }
    public float MaxCorrection { get; private set; }
    public float LastCorrection { get; private set; }
    public double Rtt { get; private set; }
    public uint LastHash { get; private set; }
    /// <summary>The number of the last command sent.</summary>
    public uint Sequence => _sequence;
    /// <summary>Snapshots thrown away because their state did not match the server's checksum.</summary>
    public int HashMismatches { get; private set; }

    /// <summary>What this client's own blow would hit as it shows the world now (the same test the server makes).</summary>
    public List<uint> SeenInReach() =>
        Connected
            ? KnownIds.Where(id => id != PlayerId && (NetKind)(id >> 24) is NetKind.Player or NetKind.Creature)
                      .Where(id => View(id) is { } v && NetWorld.InReach(Predicted, new Vector2(v.Position.X, v.Position.Z))).ToList()
            : [];

    /// <summary>The server time the client shows the others at (its estimate of the server clock − delay).</summary>
    public double RenderTime => _clock - (Interpolate ? Delay : 0);

    public IEnumerable<uint> KnownIds => _buffer.Keys;

    /// <summary>One client tick: take the packets; send Hello until welcomed, then the command for this tick.</summary>
    public void Step(double now, NetInput command)
    {
        _clock += Dt;
        while (_transport.TryReceive(out _, out var data))
        {
            if (NetProtocol.Read(data) is { } m)
                Handle(m, now);
        }
        if (!Connected)
        {
            if (now - _helloAt >= 0.5)
            {
                _helloAt = now;
                _transport.Send(_server, NetProtocol.Hello(Name, _token, WantedSlot is >= 0 and < 255 ? (byte)WantedSlot : NetMessage.AnySlot));
            }
            return;
        }
        var input = command with { Sequence = ++_sequence, ViewTime = (float)RenderTime };
        _pending.Add(input);
        _sentAt[input.Sequence] = now;
        if (Predict)
            Predicted = NetWorld.Step(Predicted, input, Dt, DoorOpen);
        var send = _pending.Skip(Math.Max(0, _pending.Count - NetProtocol.MaxInputsPerPacket)).ToList();
        _transport.Send(_server, NetProtocol.Input(_lastTick, _ackEvent, send));
    }

    private void Handle(NetMessage m, double now)
    {
        switch (m.Kind)
        {
            case NetMessageKind.Welcome when !Connected:
                if (m.WorldId != NetWorld.WorldId)
                    return;
                Connected = true;
                Slot = m.Slot;
                PlayerId = m.PlayerId;
                TickRate = m.TickRate;
                Predicted = NetWorld.Spawn(m.Slot);
                break;
            case NetMessageKind.Snapshot when Connected:
                if (m.Tick <= _lastTick)
                {
                    StaleSnapshots++;
                    return;
                }
                if (NetWorld.Hash(m.Entities) != m.Hash)
                {
                    // the state does not add up to the server's sum: a damaged packet — wait for the next one
                    HashMismatches++;
                    return;
                }
                Snapshots++;
                _lastTick = m.Tick;
                LastHash = m.Hash;
                double serverTime = m.Tick / (double)TickRate;
                if (!_clockSet || Math.Abs(serverTime - _clock) > 0.5)
                {
                    _clock = serverTime;
                    _clockSet = true;
                }
                else
                {
                    _clock += (serverTime - _clock) * 0.1;
                }
                foreach (var e in m.Entities)
                {
                    if (!_buffer.TryGetValue(e.NetId, out var list))
                        _buffer[e.NetId] = list = new();
                    list.Add((m.Tick, e));
                    if (list.Count > TickRate * 3)
                        list.RemoveAt(0);
                    if (e.NetId == NetWorld.DoorId)
                        DoorOpen = e.State == 1;
                }
                foreach (var id in _buffer.Keys.Where(id => m.Entities.All(e => e.NetId != id)).ToList())
                    _buffer.Remove(id);
                foreach (var ev in m.Events.OrderBy(e => e.Sequence))
                {
                    if (ev.Sequence != _ackEvent + 1)
                        continue;
                    _events.Add(ev);
                    _ackEvent = ev.Sequence;
                }
                if (_sentAt.TryGetValue(m.LastInput, out var sent))
                    Rtt = Rtt == 0 ? now - sent : Rtt + (now - sent - Rtt) * 0.1;
                foreach (var old in _sentAt.Keys.Where(k => k <= m.LastInput).ToList())
                    _sentAt.Remove(old);
                Reconcile(m);
                break;
        }
    }

    private void Reconcile(NetMessage m)
    {
        if (m.Entities.FirstOrDefault(e => e.NetId == PlayerId) is not { NetId: not 0 } own)
            return;
        Authoritative = own;
        _pending.RemoveAll(i => i.Sequence <= m.LastInput);
        if (!Predict)
        {
            Predicted = NetBody.From(own);
            return;
        }
        var body = NetBody.From(own);
        foreach (var i in _pending)
            body = NetWorld.Step(body, i, Dt, DoorOpen);
        LastCorrection = Vector2.Distance(body.Position, Predicted.Position);
        if (LastCorrection > 0.01f)
            Corrections++;
        MaxCorrection = Math.Max(MaxCorrection, LastCorrection);
        Predicted = body;
    }

    /// <summary>
    /// What the client shows for an entity: its own character predicted (or the server's last word without
    /// prediction); the others between the buffered snapshots at <see cref="RenderTime"/> (or the newest one).
    /// </summary>
    public NetEntity? View(uint id)
    {
        if (id == PlayerId && Connected)
            return Predict || Authoritative == null
                ? new NetEntity(id, Predicted.Position3, Predicted.Yaw, Predicted.Velocity3, 0)
                : Authoritative;
        if (!_buffer.TryGetValue(id, out var list) || list.Count == 0)
            return null;
        if (!Interpolate)
            return list[^1].State;
        double tick = RenderTime * TickRate;
        if (tick <= list[0].Tick)
            return list[0].State;
        for (int k = 1; k < list.Count; k++)
        {
            if (list[k].Tick >= tick)
            {
                var (t0, a) = list[k - 1];
                var (t1, b) = list[k];
                return Lerp(a, b, (float)((tick - t0) / Math.Max(1, t1 - t0)));
            }
        }
        return list[^1].State;   // no newer snapshot yet: hold the last one (no guessing ahead)
    }

    public static NetEntity Lerp(NetEntity a, NetEntity b, float f)
    {
        f = Math.Clamp(f, 0, 1);
        float dy = b.Yaw - a.Yaw;
        dy = MathF.IEEERemainder(dy, MathF.Tau);
        return new NetEntity(b.NetId, Vector3.Lerp(a.Position, b.Position, f), a.Yaw + dy * f, Vector3.Lerp(a.Velocity, b.Velocity, f), f < 0.5f ? a.State : b.State);
    }

    public void Leave()
    {
        if (Connected)
            _transport.Send(_server, NetProtocol.Bye());
        Connected = false;
    }

    public void Dispose() => _transport.Dispose();
}
