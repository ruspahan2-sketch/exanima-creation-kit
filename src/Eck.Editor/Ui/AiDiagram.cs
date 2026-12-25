using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Eck.Core.Ai;
using Eck.Core.Game;

namespace Eck.Editor.Ui;

/// <summary>
/// The picture of how the game's AI decides (research ai §3–4, ai_search_approach): left — the circles of seeing from
/// above (notice, asleep, lost) at the engine's or the project's numbers; right — the decision states (calm, watch,
/// fight, running after the target, a target out of sight, flee) with the conditions the code checks. Only what the
/// code does is drawn.
/// </summary>
public sealed class AiDiagram : Control
{
    private static readonly Color Notice = Color.FromRgb(0xF0, 0xA0, 0x40);
    private static readonly Color Sleep = Color.FromRgb(0x6A, 0xA8, 0xF0);
    private static readonly Color Lost = Color.FromRgb(0xE0, 0x6A, 0x5A);
    private static readonly Color Calm = Color.FromRgb(0x7C, 0xC4, 0x7A);
    private static readonly Color Watch = Color.FromRgb(0xE8, 0xD0, 0x5A);
    private static readonly Color Fight = Color.FromRgb(0xE0, 0x6A, 0x5A);
    private static readonly Color Flee = Color.FromRgb(0xB0, 0x8C, 0xF0);
    private static readonly Color Chase = Color.FromRgb(0x4F, 0xC8, 0xC0);
    private static readonly Color Hidden = Color.FromRgb(0xB8, 0xB4, 0xAC);
    private static readonly Color Ink = Color.FromRgb(0xE6, 0xE2, 0xDA);
    private static readonly Color Faint = Color.FromRgb(0x9A, 0x96, 0x90);

    public float DetectionMetres { get; private set; } = AiEngineSettings.Game.Detection;
    public float KeepMetres { get; private set; } = AiEngineSettings.Game.Keep;
    public float RestraintSquare { get; private set; } = AiEngineSettings.Game.Square;
    public float ChaseStillMetres { get; private set; } = AiEngineSettings.Game.ChaseStill;
    public float ChaseMovingMetres { get; private set; } = AiEngineSettings.Game.ChaseMoving;
    public float MemoryFactor { get; private set; } = AiEngineSettings.Game.Memory;

    /// <summary>How many circles and states were drawn last time (the self-test).</summary>
    public int DrawnCircles { get; private set; }
    public int DrawnStates { get; private set; }

    public AiDiagram()
    {
        Height = 336;
        ClipToBounds = true;
    }

    public void Show(AiEngineSettings engine)
    {
        DetectionMetres = engine.DetectionMetres ?? AiEngineSettings.Game.Detection;
        KeepMetres = engine.KeepMetres ?? AiEngineSettings.Game.Keep;
        RestraintSquare = engine.RestraintSquare ?? AiEngineSettings.Game.Square;
        ChaseStillMetres = engine.ChaseStillMetres ?? AiEngineSettings.Game.ChaseStill;
        ChaseMovingMetres = engine.ChaseMovingMetres ?? AiEngineSettings.Game.ChaseMoving;
        MemoryFactor = engine.MemoryFactor ?? AiEngineSettings.Game.Memory;
        InvalidateVisual();
    }

    public override void Render(DrawingContext g)
    {
        var size = Bounds.Size;
        g.FillRectangle(new SolidColorBrush(Color.FromRgb(0x1A, 0x19, 0x18)), new Rect(size));
        double split = Math.Min(size.Width * 0.42, 460);
        DrawCircles(g, new Rect(0, 0, split, size.Height));
        DrawStates(g, new Rect(split, 0, size.Width - split, size.Height));
    }

    private void DrawCircles(DrawingContext g, Rect area)
    {
        DrawnCircles = 0;
        Text(g, "Что видит существо (сверху)", new Point(area.X + 12, 8), 13, Ink, true);
        double lost = DetectionMetres + KeepMetres;
        double fit = Math.Min(area.Width * 0.27, area.Height * 0.40);
        var centre = new Point(area.X + 14 + fit, area.Y + area.Height * 0.55);
        double scale = fit / Math.Max(lost, 1);
        void Circle(double metres, Color c, bool dashed, double alpha)
        {
            var pen = new Pen(new SolidColorBrush(c), 2, dashed ? new DashStyle([5, 4], 0) : null);
            g.DrawEllipse(new SolidColorBrush(c, alpha), pen, centre, metres * scale, metres * scale);
            DrawnCircles++;
        }
        Circle(lost, Lost, true, 0.06);
        Circle(DetectionMetres, Notice, false, 0.14);
        Circle(DetectionMetres * AiRules.SleepFactor, Sleep, true, 0.16);
        // the creature and its gaze (no facing term in noticing: all round)
        g.DrawEllipse(new SolidColorBrush(Ink), null, centre, 5, 5);
        Text(g, "существо", new Point(centre.X + 8, centre.Y - 8), 11, Ink);

        // legend
        double x = centre.X + fit + 16, y = area.Y + 40;
        void Legend(Color c, string what, bool dashed)
        {
            g.DrawLine(new Pen(new SolidColorBrush(c), 3, dashed ? new DashStyle([4, 3], 0) : null), new Point(x, y + 8), new Point(x + 22, y + 8));
            Text(g, what, new Point(x + 28, y), 11, Ink);
            y += 34;
        }
        Legend(Notice, $"замечает: {DetectionMetres.ToString("0.#", CultureInfo.CurrentCulture)} м", false);
        Legend(Sleep, $"спящее: {(DetectionMetres * AiRules.SleepFactor).ToString("0.#", CultureInfo.CurrentCulture)} м", true);
        Legend(Lost, $"теряет цель: {lost.ToString("0.#", CultureInfo.CurrentCulture)} м", true);
        Text(g, "только при прямой видимости;\nразница высот до 1,5 м;\nсвет и шум не учитываются", new Point(x, y), 10, Faint);
    }

    private void DrawStates(DrawingContext g, Rect area)
    {
        DrawnStates = 0;
        Text(g, $"Как решает ({GameTime.StepsPerSecond} раза в секунду)", new Point(area.X + 12, 8), 13, Ink, true);
        const double gap = 34;
        double w = Math.Min(176, (area.Width - 32 - 3 * gap) / 4), h = 58;
        double Column(int k) => area.X + 16 + k * (w + gap);
        double top = area.Y + 40, low = area.Y + 160;
        var calm = new Rect(Column(0), top + 60, w, h);
        var watch = new Rect(Column(1), top, w, h);
        var fight = new Rect(Column(2), top, w, h);
        var chase = new Rect(Column(3), top, w, h);
        var flee = new Rect(Column(1), low, w, h);
        var hidden = new Rect(Column(3), low, w, h);
        Box(g, calm, Calm, "Покой", "занятие: стоит, спит,\nдозор, бродит");
        Box(g, watch, Watch, "Настороже", "тревога > 1:\nсмотрит, подходит");
        Box(g, fight, Fight, "Бой", "враждебность + тревога\n> порога + страх");
        Box(g, chase, Chase, "Погоня", $"цель стоит: > {Span(ChaseStillMetres, AiRules.ChaseStillSpread)} м,\nидёт: > {Span(ChaseMovingMetres, AiRules.ChaseMovingSpread)} м — бежит");
        Box(g, flee, Flee, "Бегство", "страх − смелость > 3\nи угроза > 0,75");
        Box(g, hidden, Hidden, "Скрылась — помнит", "враждебность + тревога\n> 2 + страх − смелость");
        Arrow(g, new Point(calm.Right, calm.Center.Y - 10), new Point(watch.Left, watch.Center.Y), Watch);
        Arrow(g, new Point(watch.Right, watch.Center.Y), new Point(fight.Left, fight.Center.Y), Fight);
        Arrow(g, new Point(calm.Right, calm.Center.Y + 10), new Point(flee.Left, flee.Center.Y), Flee);
        Arrow(g, new Point(fight.Center.X, fight.Bottom), new Point(flee.Right, flee.Center.Y), Flee);
        Arrow(g, new Point(fight.Right, fight.Center.Y - 8), new Point(chase.Left, chase.Center.Y - 8), Chase);
        Arrow(g, new Point(chase.Left, chase.Center.Y + 10), new Point(fight.Right, fight.Center.Y + 10), Fight);
        Arrow(g, new Point(chase.Center.X, chase.Bottom), new Point(hidden.Center.X, hidden.Top), Hidden);
        // forgotten: back to what it was doing, under the row of states
        double under = hidden.Bottom + 12;
        var back = new Pen(new SolidColorBrush(Calm), 2);
        g.DrawLine(back, new Point(hidden.Center.X, hidden.Bottom), new Point(hidden.Center.X, under));
        g.DrawLine(back, new Point(hidden.Center.X, under), new Point(calm.Center.X, under));
        Arrow(g, new Point(calm.Center.X, under), new Point(calm.Center.X, calm.Bottom), Calm);
        Text(g, "забыло —\nк своему занятию", new Point(Column(2) + 30, under - 32), 10, Faint);

        string threshold = $"Порог боя = 2 + c + {RestraintSquare.ToString("0.##", CultureInfo.CurrentCulture)}·c²  (c — «сдержанность» отношения ролей, 0…1)";
        Text(g, threshold, new Point(area.X + 16, area.Bottom - 82), 11, Ink);
        string hostility = GameTime.HalfLife(AiRules.HostilityDecay).ToString("0", CultureInfo.CurrentCulture);
        string concern = GameTime.HalfLife(AiRules.ConcernDecayOf(MemoryFactor)).ToString("0", CultureInfo.CurrentCulture);
        Text(g, "Враждебность копится, пока существо видит того, кого не любит по ролям: ×(1 + агрессия/100).\n" +
                $"Без врага на виду она гаснет вдвое за {hostility} с, тревога — за {concern} с. Искать на последнем месте не умеет.\n" +
                "Спящее просыпается при любом решении «настороже» и выше. Ударили — бой при любом занятии.", new Point(area.X + 16, area.Bottom - 62), 10, Faint);
    }

    /// <summary>«6–8»: a distance the game varies at random by up to <paramref name="spread"/> units.</summary>
    private static string Span(float metres, float spread) =>
        $"{metres.ToString("0.#", CultureInfo.CurrentCulture)}–{(metres + spread / 100).ToString("0.#", CultureInfo.CurrentCulture)}";

    private void Box(DrawingContext g, Rect r, Color c, string title, string text)
    {
        g.DrawRectangle(new SolidColorBrush(c, 0.18), new Pen(new SolidColorBrush(c), 2), r, 6, 6);
        Text(g, title, new Point(r.X + 8, r.Y + 4), 13, c, true);
        Text(g, text, new Point(r.X + 8, r.Y + 22), 10, Ink);
        DrawnStates++;
    }

    private static void Arrow(DrawingContext g, Point a, Point b, Color c)
    {
        var pen = new Pen(new SolidColorBrush(c), 2);
        g.DrawLine(pen, a, b);
        var d = b - a;
        double len = Math.Sqrt(d.X * d.X + d.Y * d.Y);
        if (len < 1)
            return;
        var u = new Vector(d.X / len, d.Y / len);
        var n = new Vector(-u.Y, u.X);
        g.DrawLine(pen, b, b - u * 10 + n * 5);
        g.DrawLine(pen, b, b - u * 10 - n * 5);
    }

    private static void Text(DrawingContext g, string text, Point at, double size, Color c, bool bold = false)
    {
        var f = new FormattedText(Tongue.T(text), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                                  new Typeface(GameLook.Font ?? FontFamily.Default, FontStyle.Normal, bold ? FontWeight.SemiBold : FontWeight.Normal), size, new SolidColorBrush(c));
        g.DrawText(f, at);
    }
}
