using System.Diagnostics;
using System.Numerics;
using Avalonia;
using Avalonia.Input;
using Avalonia.Threading;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Editor.Scene;
using Eck.Editor.View;

namespace Eck.Editor.Ui;

public sealed partial class MainWindow
{
    /// <summary>
    /// The brush of the ground in the view: the pointer's ray meets the ground, a circle lies on it; while the button is held the brush works thirty times a second.
    /// </summary>
    internal sealed class GroundPaint : ViewBrush
    {
        private static readonly Vector4 Up = new(0.35f, 1f, 0.45f, 1f), Other = new(1f, 0.32f, 0.28f, 1f), Colours = new(1f, 0.85f, 0.25f, 1f), Wet = new(0.35f, 0.75f, 1f, 1f), Plain = new(0.9f, 0.9f, 0.9f, 1f);
        private readonly MainWindow w;
        private readonly DispatcherTimer _timer;
        private readonly Stopwatch _clock = new();
        private GroundStroke? _stroke;
        private Vector3? _hover, _last;
        private bool _other, _held, _sea;
        private float _level;
        private int _edits, _laid, _floors;

        public GroundPaint(MainWindow window)
        {
            w = window;
            _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => Tick());
            _timer.Stop();
        }

        private Ground? Land => w._doc?.Ground;
        private GroundView? Shown => w._builder?.Ground;

        /// <summary>How long the last step of a stroke took, ms (the self-test).</summary>
        public double LastStep { get; private set; }

        /// <summary>The brush goes off: a stroke that still runs is kept.</summary>
        public void Stop()
        {
            _timer.Stop();
            _held = false;
            if (_stroke != null)
                End(true);
        }

        // ------------------------------------------------ the view's pointer

        private Vector3? Under(Point p)
        {
            var (from, along) = View.RayAt(p);
            return Shown?.Hit(from, along);
        }

        protected internal override void Hover(Point p, KeyModifiers mods)
        {
            _other = mods.HasFlag(KeyModifiers.Control);
            _hover = Under(p);
            Draw();
        }

        protected internal override void Press(Point p, KeyModifiers mods)
        {
            _hover = Under(p);
            if (_hover is not { } at || !Begin(at, mods.HasFlag(KeyModifiers.Control)))
                return;
            _held = true;
            Rub(at, 0.033f);
            _clock.Restart();
            _timer.Start();
        }

        protected internal override void Stroke(Point p, KeyModifiers mods) => _hover = Under(p) ?? _hover;

        protected internal override void Release(bool keep)
        {
            _timer.Stop();
            _held = false;
            End(keep);
        }

        protected internal override void Leave()
        {
            if (_held)
                return;
            _hover = null;
            Draw();
        }

        private void Tick()
        {
            if (!_held || _hover is not { } at)
                return;
            float seconds = Math.Clamp((float)_clock.Elapsed.TotalSeconds, 0.01f, 0.1f);
            _clock.Restart();
            Rub(at, seconds);
        }

        // ------------------------------------------------ a stroke (the self-test calls these with places of the level)

        /// <summary>A stroke starts at a place; false — there is no ground to work on yet.</summary>
        public bool Begin(Vector3 at, bool other)
        {
            if (w._doc is not { Grid: { } grid } || Land is not { } ground || Shown == null)
            {
                w._status.Text = "Земля ещё готовится: картинки набора читаются. Попробуйте через секунду.";
                return false;
            }
            _other = other;
            _stroke = new GroundStroke(ground, grid);
            _last = null;
            (_edits, _laid, _floors) = (0, 0, 0);
            var here = ground.VertexAt(at.X, at.Z);
            _level = ground.HeightOf(here.X, here.Z);
            if (w._groundTool == GroundTool.Water)
            {
                _sea = w._groundSea;
                // begun in a lake, the same lake goes on; the sea of a level is as high everywhere
                if (ground.Pools.TryGetValue((here.X / Ground.T, here.Z / Ground.T), out var water) && _level < water.Level + (water.Sea ? GroundWater.RunsUp : 0))
                    (_level, _sea) = (water.Level, water.Sea);
                else
                    _level = _sea && ground.Pools.Values.Where(p => p.Sea).Select(p => (float?)p.Level).FirstOrDefault() is { } sea ? sea : _level - (_sea ? 24 : 12);
            }
            _hover = at;
            return true;
        }

        /// <summary>The brush rubs a place for so long; the way from the last place gets its part of the time.</summary>
        public void Rub(Vector3 at, float seconds)
        {
            if (_stroke is not { } stroke || w._doc is not { Grid: { } grid } doc)
                return;
            long start = Stopwatch.GetTimestamp();
            var from = _last ?? at;
            float radius = w._groundRadius, way = Vector2.Distance(new Vector2(from.X, from.Z), new Vector2(at.X, at.Z));
            int steps = Math.Clamp((int)MathF.Ceiling(way / (radius * 0.3f)), 1, 24);
            for (int k = 1; k <= steps; k++)
            {
                var p = Vector3.Lerp(from, at, k / (float)steps);
                Touch(stroke, doc, grid, new Vector2(p.X, p.Z), radius, seconds / steps);
            }
            _last = at;
            Shown?.Refresh(stroke.Fresh());
            Shown?.Pools();
            Draw();
            LastStep = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }

        private void Touch(GroundStroke stroke, LevelDocument doc, RfcGridChunk grid, Vector2 at, float radius, float seconds)
        {
            float s = w._groundStrength;
            var tool = w._groundTool;
            if (tool == GroundTool.Floor)
            {
                Cells(stroke, doc, grid, at, radius, ground: _other);
                return;
            }
            // a stone floor gives way to what is put on it; what only evens the ground out, or takes something away, leaves it
            if (tool is GroundTool.Raise or GroundTool.Rough || !_other && tool is GroundTool.Paint or GroundTool.Water or GroundTool.Hole)
                Cells(stroke, doc, grid, at, radius, ground: true);
            float soon = 1 - MathF.Exp(-seconds * (1.5f + 14 * s));
            switch (tool)
            {
                case GroundTool.Raise:
                    stroke.Touch(_other ? GroundAct.Lower : GroundAct.Raise, at, radius, (15 + 385 * s * s) * seconds);
                    break;
                case GroundTool.Smooth:
                    stroke.Touch(GroundAct.Smooth, at, radius, soon);
                    break;
                case GroundTool.Level:
                    stroke.Touch(GroundAct.Level, at, radius, soon, level: _level);
                    break;
                case GroundTool.Rough:
                    stroke.Touch(GroundAct.Rough, at, radius, (_other ? -1 : 1) * (3 + 37 * s));
                    break;
                case GroundTool.Paint:
                    stroke.Touch(GroundAct.Paint, at, radius, s > 0.97f ? 1 : 1 - MathF.Exp(-seconds * (2 + 60 * s * s)), _other ? null : w._groundLayer);
                    break;
                case GroundTool.Water when _other:
                    stroke.Dry(at, radius);
                    break;
                case GroundTool.Water:
                    stroke.Pour(at, radius, _sea ? 40 + 260 * s : 20 + 130 * s, _level, Shown?.Palette is { } palette ? GroundNames.BedOf(palette, _sea) : null, _sea);
                    break;
                case GroundTool.Hole:
                    stroke.Touch(_other ? GroundAct.Fill : GroundAct.Hole, at, radius, 1);
                    break;
            }
        }

        /// <summary>The cells under the brush show the ground from now on, or a floor again.</summary>
        private void Cells(GroundStroke stroke, LevelDocument doc, RfcGridChunk grid, Vector2 at, float radius, bool ground)
        {
            GridBrush? brush = null;
            var laid = new List<(int, int)>();
            foreach (var (c, r) in CellsUnder(grid, at, radius * 0.8f))
            {
                if (!GridBrush.IsBuilt(grid, c, r) || Ground.IsGround(grid, c, r) == ground)
                    continue;
                brush ??= new GridBrush(grid, w.SetPieces, w.SetPieces, seed: doc.Version + 1);
                if (ground ? brush.MakeGround(c, r) : brush.MakeFloor(c, r))
                    laid.Add((c, r));
            }
            if (brush is not { Changed: true })
                return;
            var was = GridState.Of(grid);
            bool WasGround(int c, int r) => c >= 0 && r >= 0 && c < grid.Width && r < grid.Height && (was.Walls[r * grid.Width + c] & LevelTerrain.TerrainCell) != 0;
            doc.SetGrid(brush.State, ground ? "Земля вместо пола" : "Пол вместо земли");
            _edits++;
            if (ground)
                foreach (var (c, r) in laid)
                    stroke.Lay(c, r, WasGround);
            (_laid, _floors) = ground ? (_laid + laid.Count, _floors) : (_laid, _floors + laid.Count);
        }

        /// <summary>The cells a circle reaches into; the one under its middle in any case.</summary>
        private static IEnumerable<(int, int)> CellsUnder(RfcGridChunk grid, Vector2 at, float reach)
        {
            if (GridBrush.CellAt(grid, new Vector3(at.X, 0, at.Y)) is not var (mc, mr))
                yield break;
            var half = new Vector2(RfcGridChunk.CellSize / 2);
            int n = (int)(reach / RfcGridChunk.CellSize) + 1;
            for (int r = Math.Max(0, mr - n); r <= Math.Min(grid.Height - 1, mr + n); r++)
                for (int c = Math.Max(0, mc - n); c <= Math.Min(grid.Width - 1, mc + n); c++)
                {
                    var centre = grid.CellCentre(c, r);
                    if ((c, r) == (mc, mr) || Vector2.Distance(Vector2.Clamp(at, centre - half, centre + half), at) < reach)
                        yield return (c, r);
                }
        }

        /// <summary>The stroke ends: <paramref name="keep"/> — into the level as one edit, else all is as it was.</summary>
        public void End(bool keep)
        {
            var stroke = _stroke;
            _stroke = null;
            _last = null;
            if (stroke == null || w._doc is not { } doc || Land is not { } ground)
                return;
            var change = stroke.End();
            if (!keep)
            {
                change?.Put(ground, undo: true);
                for (int k = 0; k < _edits; k++)
                    doc.Undo();
                if (change != null)
                    w.GroundChanged(change);
                w._world.Touch();
                w._status.Text = "Мазок отменён.";
                Draw();
                return;
            }
            if (change == null && _edits == 0)
            {
                w._status.Text = w._groundTool == GroundTool.Floor && !_other ? "Здесь уже пол — или в сетке этого уровня нет ни одного набора пола: добавьте клетку кистью стен и пола (B)."
                    : "Кисть ничего не изменила: под ней нет земли. Каменный пол становится землёй, когда его поднимают или красят.";
                Draw();
                return;
            }
            var text = Describe();
            int moved = 0;
            if (change != null)
            {
                doc.SetGround(change, text);
                _edits++;
                moved = w.GoWithGround(doc, change, text);
                _edits += moved > 0 ? 1 : 0;
            }
            doc.Join(_edits, text);
            w._world.Touch();
            w._status.Text = $"{text}. Ctrl+Z — отменить, Ctrl+S — сохранить в проект." + (moved > 0 ? $" Вместе с землёй переставлено вещей: {moved}." : "") +
                             (_laid > 0 ? $" Клеток с полом стало землёй: {_laid} (вернуть — «Снова пол»)." : "") +
                             (stroke.Full ? " Часть краски не легла: на участке 48 × 48 м у игры не больше одиннадцати красок." : "");
            Log.Info("ground", $"{text}: участков {change?.After.Count ?? 0}, клеток землёй {_laid}, полом {_floors}, вещей переставлено {moved}");
            Draw();
        }

        private string Describe() => w._groundTool switch
        {
            GroundTool.Raise => _other ? "Земля: опустить" : "Земля: поднять",
            GroundTool.Smooth => "Земля: сгладить",
            GroundTool.Level => "Земля: выровнять",
            GroundTool.Rough => "Земля: неровности",
            GroundTool.Paint => _other ? "Земля: стереть краску" : $"Земля: «{(w._groundLayer is { } l ? GroundNames.OfPaint(l) : "")}»",
            GroundTool.Water => _other ? "Земля: убрать воду" : _sea ? "Земля: море" : "Земля: вода",
            GroundTool.Hole => _other ? "Земля: закрыть дыру" : "Земля: дыра",
            _ => _other ? "Земля вместо пола" : "Пол вместо земли",
        };

        public void Refresh() => Draw();

        // ------------------------------------------------ the circle

        private void Draw()
        {
            var lines = w._world.ToolLines;
            lines.Clear();
            if (_hover is { } at && w.GroundOn)
            {
                var colour = _other ? Other : w._groundTool switch { GroundTool.Paint => Colours, GroundTool.Water => Wet, GroundTool.Raise => Up, _ => Plain };
                Circle(lines, at, w._groundRadius, colour);
                if (w._groundTool is not (GroundTool.Floor or GroundTool.Hole))
                    Circle(lines, at, w._groundRadius * 0.5f, colour with { W = 0.35f });
                lines.Add((at, at + new Vector3(0, MathF.Max(20, w._groundRadius * 0.12f), 0), colour));
            }
            w._view.Redraw();
        }

        private void Circle(List<(Vector3, Vector3, Vector4)> lines, Vector3 at, float radius, Vector4 colour)
        {
            const int parts = 72;
            Vector3 Point(int k)
            {
                float a = k * MathF.Tau / parts, x = at.X + MathF.Cos(a) * radius, z = at.Z + MathF.Sin(a) * radius;
                return new Vector3(x, (Shown?.HeightAt(x, z) ?? 0) + 5, z);
            }
            var last = Point(0);
            for (int k = 1; k <= parts; k++)
            {
                var next = Point(k);
                lines.Add((last, next, colour));
                last = next;
            }
        }
    }
}
