using System.Net;
using System.Numerics;
using Eck.Core.Net;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>The network prototype (spec §16): protocol, the two-character sync on a simulated and on a real (loopback UDP) network.</summary>
public sealed class NetTests(ITestOutputHelper output)
{
    [Fact]
    public void Packets_read_back_as_written_and_strangers_are_refused()
    {
        var hello = NetProtocol.Read(NetProtocol.Hello("Игрок 1", 77))!;
        Assert.Equal((NetMessageKind.Hello, "Игрок 1", 77u), (hello.Kind, hello.Name, hello.Token));
        Assert.Equal(NetMessage.AnySlot, hello.WantedSlot);
        Assert.Equal(2, NetProtocol.Read(NetProtocol.Hello("Игрок 3", 78, 2))!.WantedSlot);
        var welcome = NetProtocol.Read(NetProtocol.Welcome(1, 0x01000001, 30, 500, NetWorld.WorldId))!;
        Assert.Equal((1, 0x01000001u, 30, 500u, NetWorld.WorldId), ((int)welcome.Slot, welcome.PlayerId, (int)welcome.TickRate, welcome.Tick, welcome.WorldId));
        NetInput[] inputs = [new(5, 127, -127, 40, NetInput.Run), new(6, 0, 0, -3, NetInput.Use)];
        var input = NetProtocol.Read(NetProtocol.Input(9, 3, inputs))!;
        Assert.Equal((9u, 3u), (input.AckTick, input.AckEvent));
        Assert.Equal(inputs, input.Inputs);
        NetEntity[] entities = [new(0x01000000, new Vector3(1, 2, 3), 0.5f, new Vector3(-1, 0, 2), 3), new(NetWorld.DoorId, Vector3.Zero, 0, Vector3.Zero, 1)];
        NetEvent[] events = [new(1, NetWorld.DoorId, NetEvents.DoorOpened, 0)];
        var snap = NetProtocol.Read(NetProtocol.Snapshot(42, 7, 0xABCD, entities, events))!;
        Assert.Equal((42u, 7u, 0xABCDu), (snap.Tick, snap.LastInput, snap.Hash));
        Assert.Equal(entities, snap.Entities);
        Assert.Equal(events, snap.Events);
        Assert.Equal(NetKind.Door, snap.Entities[1].Kind);
        Assert.Null(NetProtocol.Read([1, 2, 3, 4, 5, 6, 7]));
        var cut = NetProtocol.Snapshot(1, 1, 1, entities, events);
        Assert.Null(NetProtocol.Read(cut.AsSpan(0, cut.Length - 1)));
    }

    [Fact]
    public void Two_characters_stay_in_sync_over_a_slow_lossy_network()
    {
        foreach (var o in new[]
                 {
                     new NetRunOptions(LatencyMs: 0, JitterMs: 0, Loss: 0),
                     new NetRunOptions(),
                     new NetRunOptions(LatencyMs: 150, JitterMs: 40, Loss: 0.2),
                     new NetRunOptions(Interpolate: false),
                     new NetRunOptions(Predict: false),
                 })
        {
            var r = NetSession.Run(o);
            output.WriteLine($"{o.LatencyMs} мс ±{o.JitterMs}, потери {o.Loss:P0}, предсказание {o.Predict}, интерполяция {o.Interpolate}: {r.Summary}");
        }
        // 100 ms ± 20, 5 % lost: the other player's picture is the server's own past (interpolation), the own
        // character needs no corrections (the same step, every command applied once), the door events arrive once
        var main = NetSession.Run(new NetRunOptions());
        Assert.True(main.EventsSame, main.Summary);
        Assert.True(main.Converged, main.Summary);
        Assert.True(main.DoorToggles >= 2, main.Summary);
        Assert.True(main.RemoteMean < 0.02 && main.RemoteMax < 0.3, main.Summary);
        Assert.True(main.Corrections <= 2, main.Summary);
        Assert.True(main.PacketsLost > 50, main.Summary);
        Assert.True(main.DownBytesPerSecond < 12 * 1024, main.Summary);

        // a fifth of the packets lost: still the same events and the same end
        var bad = NetSession.Run(new NetRunOptions(LatencyMs: 150, JitterMs: 40, Loss: 0.2));
        Assert.True(bad.EventsSame && bad.Converged && bad.SkippedInputs == 0, bad.Summary);

        // without interpolation the picture jumps between snapshots: farther from the server's state at that time
        var jumpy = NetSession.Run(new NetRunOptions(Interpolate: false));
        Assert.True(jumpy.RemoteMean > main.RemoteMean * 3, $"{jumpy.RemoteMean} / {main.RemoteMean}");

        // four players (the server's limit)
        var four = NetSession.Run(new NetRunOptions(Clients: 4, Seconds: 8));
        Assert.True(four.EventsSame && four.Converged, four.Summary);

        // every player gets the place it asked for, whatever order the greetings arrive in (30 % of them lost)
        using var order = new NetSession(new NetRunOptions(Clients: 4, LatencyMs: 100, JitterMs: 80, Loss: 0.3, Seed: 5));
        for (int t = 0; t < 4 * 30; t++)
            order.Step();
        Assert.All(order.Clients, c => Assert.True(c.Connected && c.Slot == c.WantedSlot, $"{c.Name}: место {c.Slot}"));
    }

    [Fact]
    public void A_blow_lands_where_the_player_saw_the_target()
    {
        // player 1 steps off the path of player 2 (a bot walking round the room), turns to whoever is nearest on its own
        // screen and strikes when that one is in reach there; 150 ms each way, the others shown 100 ms in the past
        NetRunReport Duel(bool compensate)
        {
            using var s = new NetSession(new NetRunOptions(LatencyMs: 150, JitterMs: 20, Loss: 0.02, Seed: 3));
            s.Server.LagCompensation = compensate;
            var me = s.Clients[0];
            int walked = 0, cool = 0;
            s.Manual = () =>
            {
                if (!me.Connected)
                    return default;
                if (walked++ < 22)
                    return new NetInput(0, 127, 0, 0, 0);
                var at = me.Predicted.Position;
                var nearest = me.KnownIds.Where(id => id != me.PlayerId && (NetKind)(id >> 24) is NetKind.Player or NetKind.Creature)
                    .Select(id => me.View(id)).OfType<NetEntity>().Select(v => new Vector2(v.Position.X, v.Position.Z))
                    .OrderBy(p => Vector2.Distance(p, at)).FirstOrDefault();
                float turn = MathF.IEEERemainder(MathF.Atan2(nearest.X - at.X, nearest.Y - at.Y) - me.Predicted.Yaw, MathF.Tau);
                byte attack = 0;
                if (--cool <= 0 && me.SeenInReach().Count > 0)
                {
                    cool = 6;
                    attack = NetInput.Attack;
                }
                return new NetInput(0, 0, 0, (sbyte)Math.Clamp(turn * 160, -127, 127), attack);
            };
            for (int t = 0; t < 40 * 30; t++)
                s.Step();
            return s.Report();
        }

        var on = Duel(true);
        var off = Duel(false);
        output.WriteLine($"с откатом: {on.Summary}");
        output.WriteLine($"без отката: {off.Summary}");
        output.WriteLine($"засчитано из увиденных: с откатом {on.BlowAgreement:P0}, без {off.BlowAgreement:P0}");
        Assert.True(on.BlowsSeen >= 5, on.Summary);
        Assert.True(on.BlowAgreement >= 0.9 && on.BlowsUnexpected <= on.BlowsSeen / 10, on.Summary);
        Assert.True(off.BlowAgreement < on.BlowAgreement, off.Summary);
        Assert.Equal(0, on.HashMismatches);
    }

    [Fact]
    public void Two_clients_sync_over_real_udp_on_this_computer()
    {
        using var server = new NetServer(new UdpTransport(new IPEndPoint(IPAddress.Loopback, 0)));
        var clients = Enumerable.Range(0, 2)
            .Select(k => new NetClient(new UdpTransport(new IPEndPoint(IPAddress.Loopback, 0)), server.Transport.Local, $"Игрок {k + 1}", seed: k))
            .ToList();
        var bots = Enumerable.Range(0, 2).Select(k => new NetBot(k)).ToList();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        double dt = 1.0 / server.TickRate, next = 0;
        int ticks = 0;
        while (clock.Elapsed.TotalSeconds < 6)
        {
            double now = clock.Elapsed.TotalSeconds;
            if (now < next)
            {
                Thread.Sleep(1);
                continue;
            }
            next += dt;
            ticks++;
            server.Step(now);
            for (int k = 0; k < clients.Count; k++)
                clients[k].Step(now, now < 4 ? bots[k].Next(clients[k], now) : default);
        }
        var truth = server.Entities();
        foreach (var c in clients)
        {
            Assert.True(c.Connected, c.Name);
            foreach (var e in truth.Where(e => e.Kind == NetKind.Player))
            {
                var seen = c.View(e.NetId);
                Assert.True(seen != null && Vector3.Distance(seen.Value.Position, e.Position) < 0.01f, $"{c.Name}: {e.NetId:X} {seen?.Position} / {e.Position}");
            }
            Assert.Equal(server.Events.Count, c.ReceivedEvents.Count + (int)c.ReceivedEvents[0].Sequence - 1);
        }
        output.WriteLine($"UDP 127.0.0.1: тиков {ticks}, игроков {server.Players.Count}, событий {server.Events.Count}; " +
                         $"RTT {clients.Average(c => c.Rtt) * 1000:0.#} мс; снимков {clients.Sum(c => c.Snapshots)}; " +
                         $"трафик сервера {server.Transport.BytesSent / 6.0 / 1024:0.#} КБ/с");
        Assert.Equal(2, server.Players.Count);
        foreach (var c in clients)
        {
            c.Leave();
            c.Dispose();
        }
    }

    [SkippableFact]
    public void A_level_gets_network_ids_kinds_and_rules()
    {
        using var game = Eck.Core.Assets.GameData.Open(RealGame.Require());
        var globals = Eck.Core.Levels.LevelObjects.Globals.Load(game);
        var path = new Eck.Core.Assets.AssetPath("Resource.rpk", "exanima01.rfc");
        var doc = new Eck.Core.Levels.LevelDocument(path, game.Read(path));
        var m = NetManifest.Build(doc, globals);
        var counts = m.Counts();
        output.WriteLine($"{m.Level}: {string.Join(", ", counts.Select(c => $"{NetManifest.KindText(c.Key)} {c.Value}"))}; событий связей {m.Events.Count}");
        foreach (var e in m.Events.Take(5))
            output.WriteLine($"  {e.FromName} → {e.ToName} ({e.Field})");
        Assert.Equal(m.Entries.Count, m.Entries.Select(e => e.NetId).Distinct().Count());
        Assert.Equal(doc.Creatures.Count, counts.GetValueOrDefault(NetKind.Creature));
        Assert.True(counts.GetValueOrDefault(NetKind.Door) > 0 && counts.GetValueOrDefault(NetKind.PhysicsObject) > 0);
        Assert.All(m.Entries, e => Assert.Equal(e.Kind, (NetKind)(e.NetId >> 24)));
        Assert.All(m.Entries, e => Assert.False(string.IsNullOrEmpty(e.Sync)));

        // the same level read again — the same ids
        var again = NetManifest.Build(new Eck.Core.Levels.LevelDocument(path, game.Read(path)), globals);
        Assert.Equal(m.Entries.Select(e => (e.NetId, e.Name)), again.Entries.Select(e => (e.NetId, e.Name)));

        using var tmp = new TempDir();
        var project = Eck.Core.Projects.EckProject.Create(tmp.Path, "net", RealGame.Require());
        var file = m.Save(project, path);
        var back = NetManifest.Load(file);
        Assert.Equal(m.Entries.Count, back.Entries.Count);
        Assert.EndsWith(Path.Combine("net", "exanima01.json"), file);
    }
}
