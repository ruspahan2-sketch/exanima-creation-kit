using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Eck.Core.Net;

namespace Eck.Editor.Ui;

/// <summary>
/// The prototype's world seen three ways side by side: the server (the truth) and what each of the first two clients
/// shows — its own character predicted (with a thin ring where the server last had it) and the others interpolated.
/// </summary>
public sealed class NetCanvas : Control
{
    private static readonly Color[] PlayerColours = [Color.FromRgb(0x5A, 0xA8, 0xF0), Color.FromRgb(0xF0, 0xA0, 0x40), Color.FromRgb(0x4C, 0xC8, 0xC0), Color.FromRgb(0xE8, 0xD4, 0x50)];
    private static readonly Color CreatureColour = Color.FromRgb(0xB0, 0x7C, 0xD8);
    private static readonly Color BarrelColour = Color.FromRgb(0x9A, 0x6A, 0x3A);
    private static readonly Color PillarColour = Color.FromRgb(0x46, 0x43, 0x3F);
    private static readonly Color Ink = Color.FromRgb(0xE6, 0xE2, 0xDA);
    private static readonly Color Faint = Color.FromRgb(0x9A, 0x96, 0x90);
    private static readonly Color Wall = Color.FromRgb(0x70, 0x6C, 0x66);

    private NetSession? _session;
    // a hit flashes on its target for a moment: (panel, target) → until (session time); events already looked at per panel
    private readonly Dictionary<(int Panel, uint Id), double> _flash = new();
    private readonly int[] _eventsSeen = new int[3];

    public int DrawnPanels { get; private set; }
    public int DrawnEntities { get; private set; }

    public void Show(NetSession? session)
    {
        _session = session;
        _flash.Clear();
        Array.Clear(_eventsSeen);
        InvalidateVisual();
    }

    public override void Render(DrawingContext g)
    {
        var size = Bounds.Size;
        g.FillRectangle(new SolidColorBrush(Color.FromRgb(0x1A, 0x19, 0x18)), new Rect(size));
        DrawnPanels = DrawnEntities = 0;
        if (_session is not { } s)
            return;
        int panels = 1 + Math.Min(2, s.Clients.Count);
        double w = size.Width / panels;
        Flashes(0, s.Server.Events, s.Time);
        Panel(g, new Rect(0, 0, w, size.Height - Legend), "Сервер — как есть на самом деле", s.Server.Entities(), null, s.Server.World.DoorOpen, s, 0);
        for (int k = 0; k < panels - 1; k++)
        {
            var c = s.Clients[k];
            var seen = new List<NetEntity>();
            if (c.Connected)
            {
                foreach (var id in c.KnownIds.Append(c.PlayerId).Distinct())
                    if (c.View(id) is { } e)
                        seen.Add(e);
            }
            Flashes(k + 1, c.ReceivedEvents, s.Time);
            Panel(g, new Rect(w * (k + 1), 0, w, size.Height - Legend), $"{c.Name} видит" + (c.Connected ? "" : " (подключается…)"), seen, c, c.DoorOpen, s, k + 1);
        }
        // one legend for all three panels
        Text(g, "синий — игрок 1, оранжевый — игрок 2, фиолетовые — существа, коричневый — бочка, тёмные круги — колонны, красное кольцо — попадание. " +
                "У игрока: сплошной кружок — как он видит, пунктирное кольцо — где его персонаж у сервера, белая обводка — свой персонаж.",
             new Point(12, size.Height - Legend + 2), 11, Faint, false, size.Width - 24);
    }

    /// <summary>Height of the legend under the panels.</summary>
    private const double Legend = 36;

    /// <summary>New «hit» events of a panel's stream start a flash on their target.</summary>
    private void Flashes(int panel, IReadOnlyList<NetEvent> events, double now)
    {
        if (_eventsSeen[panel] > events.Count)
            _eventsSeen[panel] = 0;
        for (int k = _eventsSeen[panel]; k < events.Count; k++)
            if (events[k].Kind == NetEvents.Hit)
                _flash[(panel, events[k].NetId)] = now + 0.4;
        _eventsSeen[panel] = events.Count;
    }

    private void Panel(DrawingContext g, Rect r, string title, IReadOnlyList<NetEntity> entities, NetClient? client, bool doorOpen, NetSession s, int panel)
    {
        DrawnPanels++;
        var inner = r.Deflate(new Thickness(10, 30, 10, 38));
        double side = Math.Min(inner.Width, inner.Height);
        var box = new Rect(inner.X + (inner.Width - side) / 2, inner.Y + (inner.Height - side) / 2, side, side);
        double scale = side / (2 * NetWorld.Half);
        Point P(float x, float z) => new(box.X + (x + NetWorld.Half) * scale, box.Y + (NetWorld.Half - z) * scale);

        Text(g, title, new Point(r.X + 12, r.Y + 8), 13, Ink, true);
        g.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x24, 0x22, 0x20)), new Pen(new SolidColorBrush(Wall), 2), box);
        foreach (var c in NetWorld.Pillars)
            g.DrawEllipse(new SolidColorBrush(PillarColour), new Pen(new SolidColorBrush(Wall), 1), P(c.X, c.Y), NetWorld.PillarRadius * scale, NetWorld.PillarRadius * scale);
        // the wall with the door
        var wallPen = new Pen(new SolidColorBrush(Wall), Math.Max(3, 0.2 * scale));
        g.DrawLine(wallPen, P(-NetWorld.Half, NetWorld.WallZ), P(-NetWorld.DoorHalfWidth, NetWorld.WallZ));
        g.DrawLine(wallPen, P(NetWorld.DoorHalfWidth, NetWorld.WallZ), P(NetWorld.Half, NetWorld.WallZ));
        var doorColour = doorOpen ? Color.FromRgb(0x7C, 0xC4, 0x7A) : Color.FromRgb(0xE0, 0x6A, 0x5A);
        if (doorOpen)
            g.DrawLine(new Pen(new SolidColorBrush(doorColour), 3), P(-NetWorld.DoorHalfWidth, NetWorld.WallZ), P(-NetWorld.DoorHalfWidth, NetWorld.WallZ + 1.3f));
        else
            g.DrawLine(new Pen(new SolidColorBrush(doorColour), Math.Max(3, 0.2 * scale)), P(-NetWorld.DoorHalfWidth, NetWorld.WallZ), P(NetWorld.DoorHalfWidth, NetWorld.WallZ));
        Text(g, doorOpen ? "дверь открыта" : "дверь закрыта", P(1, NetWorld.WallZ + 0.4f), 10, doorColour);

        foreach (var e in entities)
        {
            DrawnEntities++;
            var at = P(e.Position.X, e.Position.Z);
            if (_flash.TryGetValue((panel, e.NetId), out var until) && until > s.Time)
            {
                double ring = NetWorld.CharacterRadius * scale + 6;
                g.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromRgb(0xFF, 0x50, 0x40)), 3), at, ring, ring);
            }
            switch (e.Kind)
            {
                case NetKind.PhysicsObject:
                    g.DrawEllipse(new SolidColorBrush(BarrelColour), new Pen(new SolidColorBrush(Ink), 1), at, NetWorld.BarrelRadius * scale, NetWorld.BarrelRadius * scale);
                    break;
                case NetKind.Creature:
                    Body(g, at, e.Yaw, scale, CreatureColour, false);
                    break;
                case NetKind.Player:
                    int slot = (int)(e.NetId & 0xFF);
                    Body(g, at, e.Yaw, scale, PlayerColours[slot % PlayerColours.Length], client != null && e.NetId == client.PlayerId);
                    Text(g, $"{slot + 1}", new Point(at.X - 3, at.Y - 7), 11, Color.FromRgb(0x10, 0x10, 0x10), true);
                    break;
            }
        }
        // where the server last had the client's own character
        if (client?.Authoritative is { } auth)
        {
            var at = P(auth.Position.X, auth.Position.Z);
            double rad = NetWorld.CharacterRadius * scale + 3;
            g.DrawEllipse(null, new Pen(new SolidColorBrush(Ink), 1, new DashStyle([2, 2], 0)), at, rad, rad);
        }
        string foot = client == null
            ? $"тик {s.Server.Tick}, игроков {s.Server.Players.Count}, событий {s.Server.Events.Count}; ударов {s.Server.Attacks}, попаданий {s.Server.Hits}" +
              (s.Server.LagCompensation ? " (с откатом)" : " (без отката)")
            : $"RTT {client.Rtt * 1000:0} мс · снимков {client.Snapshots} · исправлений {client.Corrections}" +
              (client.Interpolate ? $" · чужие на {client.Delay * 1000:0} мс в прошлом" : " · без интерполяции");
        Text(g, foot, new Point(r.X + 12, r.Bottom - 34), 11, Faint, false, r.Width - 24);
    }

    private static void Body(DrawingContext g, Point at, float yaw, double scale, Color c, bool own)
    {
        double rad = NetWorld.CharacterRadius * scale;
        g.DrawEllipse(new SolidColorBrush(c), new Pen(new SolidColorBrush(own ? Colors.White : Color.FromRgb(0x10, 0x10, 0x10)), own ? 2 : 1), at, rad, rad);
        var dir = new Vector(Math.Sin(yaw), -Math.Cos(yaw));
        g.DrawLine(new Pen(new SolidColorBrush(c), 2), at + dir * rad, at + dir * (rad * 2.2));
    }

    private static void Text(DrawingContext g, string text, Point at, double size, Color c, bool bold = false, double width = 0)
    {
        var f = new FormattedText(Tongue.T(text), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                                  new Typeface(GameLook.Font ?? FontFamily.Default, FontStyle.Normal, bold ? FontWeight.SemiBold : FontWeight.Normal), size, new SolidColorBrush(c));
        if (width > 0)
        {
            // wrapped inside its panel, at most two lines
            f.MaxTextWidth = width;
            f.MaxLineCount = 2;
            f.Trimming = TextTrimming.CharacterEllipsis;
        }
        g.DrawText(f, at);
    }
}
