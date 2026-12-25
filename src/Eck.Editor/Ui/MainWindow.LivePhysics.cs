using System.Diagnostics;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Threading;
using Eck.Core.Characters;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Core.Physics;
using Eck.Editor.App;
using Eck.Editor.Render;
using Eck.Editor.Scene;
using Eck.Editor.View;

namespace Eck.Editor.Ui;

/// <summary>
/// The «Физика» mode (0.9.50): the level's things are taken with the left button as in the game and hang on the mouse; they
/// bump into the walls and one another, fall and come to rest where they are let go. Creatures and the character are taken too:
/// they stay upright and stand where they land. Everything sleeps until it is touched (<see cref="LivePhysics"/>). When all is
/// still again, whatever moved is one edit of the level (Ctrl + Z).
/// </summary>
public sealed partial class MainWindow
{
    private sealed class LiveBody
    {
        public required object Record;
        public required object Entry;
        public required LivePhysics.Thing Thing;
        public required List<RenderItem> Items;
        /// <summary>What the record was before it moved (<see cref="SavedMatrix"/>), null — it has not moved since the last edit.</summary>
        public float[]? Saved;
    }

    /// <summary>How far round what moves the level is solid, centimetres.</summary>
    private const float LiveReach = 1800f;

    private LivePhysics? _live;
    private DispatcherTimer? _liveTimer;
    private readonly Stopwatch _liveClock = new();
    private readonly Dictionary<object, LiveBody> _liveBodies = new(ReferenceEqualityComparer.Instance);
    private readonly List<Vector3> _liveCentres = new();
    private bool _liveCommit, _liveStale;
    private ToggleButton? _liveButton;

    public bool PhysicsOn => _live != null;
    /// <summary>How many things of the level can be taken now (the self-test).</summary>
    public int LiveThings => _live?.Things ?? 0;
    /// <summary>A thing of the level that can be taken now (the self-test).</summary>
    public bool CanBeTaken(object record) => _liveBodies.ContainsKey(record);
    /// <summary>Where the point held is and where the hand draws it (the self-test).</summary>
    public (Vector3 At, Vector3 To) LiveHand => _live is { Held: not null } l ? (l.HeldPoint, l.Hand) : default;
    /// <summary>Something is still moving.</summary>
    public bool LiveMoves => _live is { Awake: true };

    private ToggleButton LiveButton()
    {
        _liveButton = Ui.Toggle("Физика", tip: "Хватать вещи, мебель и существ мышью, как в игре: они сталкиваются, падают и ложатся сами. Колесо — выше и ниже, " +
                                               "Shift + колесо — повернуть, Ctrl + колесо — наклонить. Клавиша P");
        _liveButton.Margin = new Thickness(2, 0);
        _liveButton.IsCheckedChanged += (_, _) => SetPhysics(_liveButton.IsChecked == true);
        return _liveButton;
    }

    /// <summary>Turns the mode on or off (P). Off: whatever still falls is put down where it is.</summary>
    public void SetPhysics(bool on)
    {
        if (on == PhysicsOn)
            return;
        if (on)
        {
            if (_doc == null)
            {
                _status.Text = NotEditableText(null);
                ShowLiveState();
                return;
            }
            SetBrush(false);
            SetGroundBrush(false);
            _view.EndTool(false);
            var sw = Stopwatch.StartNew();
            _live = new LivePhysics();
            _liveCentres.Clear();
            MakeSolid(_characterPoint?.Feet ?? _view.Camera.Pivot);
            if (_view.FreeCamera)
                MakeSolid(_view.Camera.Pivot);
            _liveClock.Restart();
            _liveTimer = new DispatcherTimer(TimeSpan.FromSeconds(1.0 / 60), DispatcherPriority.Render, (_, _) => LiveTick());
            _liveTimer.Start();
            _status.Text = $"Физика включена: можно хватать мышью вещей и существ — {_live.Things}. Колесо — выше и ниже, Shift + колесо — повернуть, Ctrl + колесо — наклонить. P — выключить.";
            Log.Info("physics", $"Режим «Физика»: тел {_live.Things}, неподвижного {_live.Statics}, готово за {sw.ElapsedMilliseconds} мс");
        }
        else
        {
            _view.EndTool(true);
            LiveFlush();
            DropLive();
            _status.Text = "Физика выключена.";
        }
        ShowLiveState();
    }

    private void DropLive()
    {
        _liveTimer?.Stop();
        _liveTimer = null;
        _live?.Dispose();
        _live = null;
        _liveBodies.Clear();
        _liveCentres.Clear();
        _struck.Clear();
        _strikes.Clear();
        ShowLiveState();
    }

    private void ShowLiveState()
    {
        if (_liveButton != null && _liveButton.IsChecked != PhysicsOn)
            _liveButton.IsChecked = PhysicsOn;
        ShowToolText();
    }

    /// <summary>What the mode does, over the view while no tool runs.</summary>
    private const string LiveText = "Физика: хватайте левой кнопкой вещи, мебель, существ и себя · колесо — выше и ниже, Shift + колесо — повернуть, Ctrl + колесо — наклонить · P — выключить";

    // ---------------------------------------------------------------- what is solid

    /// <summary>The level round a point becomes solid: things that can be taken as bodies, the rest as it stands.</summary>
    private void MakeSolid(Vector3 centre)
    {
        if (_live is not { } live || _doc == null || _liveCentres.Any(c => Vector2.Distance(new(c.X, c.Z), new(centre.X, centre.Z)) < LiveReach * 0.5f && MathF.Abs(c.Y - centre.Y) < LiveReach * 0.5f))
            return;
        _liveCentres.Add(centre);
        var (min, max) = (centre - new Vector3(LiveReach), centre + new Vector3(LiveReach));
        var byRecord = new Dictionary<object, (object Entry, List<RenderItem> Items)>(ReferenceEqualityComparer.Instance);
        var still = new Dictionary<object, List<RenderItem>>(ReferenceEqualityComparer.Instance);
        foreach (var item in _world.Items)
        {
            if (!item.Visible || item.Layer == GhostLayer || !_world.LayerVisible(item.Layer))
                continue;
            var (bmin, bmax) = item.WorldBounds;
            if (bmax.X < min.X || bmin.X > max.X || bmax.Y < min.Y || bmin.Y > max.Y || bmax.Z < min.Z || bmin.Z > max.Z)
                continue;
            if (EditableRecord(item.Tag) is { } record && item.Tag is { } entry)
            {
                if (_liveBodies.ContainsKey(record) || live.HasStatic(entry))
                    continue;
                if (!byRecord.TryGetValue(record, out var r))
                    byRecord[record] = r = (entry, new());
                r.Items.Add(item);
            }
            else if (!live.HasStatic(item) && item.Layer != "character")
            {
                still[item] = [item];
            }
        }
        foreach (var (record, (entry, some)) in byRecord)
        {
            // all of it, also what sticks out of the reach
            var items = some.Count > 0 ? _world.Items.Where(i => ReferenceEquals(i.Tag, entry)).ToList() : some;
            var m = LevelDocument.MatrixOf(record);
            LivePhysics.Thing? thing = null;
            if (entry is LevelView.IBody)
            {
                if (record is RfcCreature { HasPose: true })
                    continue;
                var (height, radius) = StandingSize(entry);
                thing = live.AddStanding(record, m, height, radius);
            }
            else if (CanTake(record, items, out float mass))
            {
                thing = live.AddThing(record, m, items.Select(i => (i.Model, i.Part, i.Local)), mass);
            }
            if (thing != null)
                _liveBodies[record] = new LiveBody { Record = record, Entry = entry, Thing = thing, Items = items };
            else
                still[entry] = items;
        }
        foreach (var (key, items) in still)
            foreach (var item in items)
                live.AddStatic(key, item.Model, item.Part, item.World);
    }

    /// <summary>
    /// What can be taken: things to pick up, weapons, clothes and shields; anything whose model has a body of its own that does not
    /// hang on links (a chest, a barrel, a stool). A door, a lever, a wall stay where they are.
    /// </summary>
    private bool CanTake(object record, List<RenderItem> items, out float mass)
    {
        var bodies = items.Select(i => PhysicsOf(i.Model)).OfType<(PhysicsModel Model, PhysicsBody[] Bodies)>().SelectMany(b => b.Bodies).ToList();
        mass = bodies.Where(b => float.IsFinite(b.Mass)).Sum(b => b.Mass);
        bool thing = record is RfcObjectInstance i && _wrappers.GetValueOrDefault(i)?.Category is LevelObjectKind.Item or LevelObjectKind.Weapon or LevelObjectKind.Apparel or LevelObjectKind.Shield;
        if (thing)
        {
            if (mass <= 0)
                mass = 2f;
            return true;
        }
        return record is RfcObjectInstance or RfcPlacement && bodies.Count > 0 && mass > 0 && bodies.All(b => b.Links.Count == 0 && float.IsFinite(b.Mass));
    }

    /// <summary>How high and how wide a body stands (centimetres): by its race.</summary>
    private (float Height, float Radius) StandingSize(object entry)
    {
        float size = 1;
        if (entry is LevelView.CreatureMarker { Look: { } look } && _game is { } game)
        {
            try
            {
                size = _raceSizes.GetValueOrDefault(look.RaceId, 0) is > 0 and var known ? known
                    : _raceSizes[look.RaceId] = RaceStats.Read(game.Read(RaceStats.Target)).FirstOrDefault(r => r.Id == look.RaceId)?["size"] ?? 1;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or KeyNotFoundException)
            {
                Log.Warn("physics", "Размер расы: " + ex.Message);
            }
        }
        return (178 * size, 27 * size);
    }

    private readonly Dictionary<int, float> _raceSizes = new();

    // ---------------------------------------------------------------- the hand

    /// <summary>A left drag in the mode: the thing under the pointer is taken; null — there is nothing to take there.</summary>
    private ViewTool? GrabUnder(Point at)
    {
        bool Taken(RenderItem i) => EditableRecord(EntryOf(i)) is { } r && _liveBodies.ContainsKey(r);
        if (_live is not { } live || _doc == null || MeantAt(at, Taken) is not { } hit)
            return null;
        MakeSolid(hit.Point);
        if (EditableRecord(EntryOf(hit.Item)) is not { } record || !_liveBodies.TryGetValue(record, out var body))
        {
            _status.Text = "Это в уровне не двигается само (стена, дверь, обстановка без физики). Передвинуть — G.";
            return null;
        }
        if (!ReferenceEquals(_selectedEntry, body.Entry))
            Select(hit.Item);
        return new GrabTool(this, live, body, hit.Point, at);
    }

    /// <summary>A thing hanging on the mouse: over whatever is under the pointer, so high as the wheel says.</summary>
    private sealed class GrabTool : ViewTool
    {
        private const float FirstLift = 25f, NoPull = 90f;
        private readonly MainWindow _w;
        private readonly LivePhysics _live;
        private readonly LiveBody _body;
        private readonly HashSet<RenderItem> _own;
        private readonly Matrix4x4 _start;
        private readonly Vector3 _off;
        private Point _last;
        private double _gone;
        private float _lift = FirstLift;
        // the surface under the pointer, looked for anew only when the pointer or the camera moved: a level is large
        private Vector3 _under;
        private (Point, Vector3, float, float, float) _seen;

        public GrabTool(MainWindow w, LivePhysics live, LiveBody body, Vector3 at, Point p)
        {
            (_w, _live, _body, _last) = (w, live, body, p);
            ConfirmOnRelease = true;
            _own = new HashSet<RenderItem>(body.Items);
            _start = LevelDocument.MatrixOf(body.Record);
            body.Saved ??= SavedMatrix(body.Record);
            live.Grab(body.Thing, at);
            // it is not pulled away the moment it is taken: the way to the point under the pointer is given up as the mouse goes
            _off = live.HeldPoint - Over(p);
        }

        public string Name => _w.NameOfRecord(_body.Record) ?? "?";
        public override string Text => $"«{Name}» в руке: ведите мышью, отпустите — упадёт. Колесо — выше и ниже (над полом {_lift:0} см), Shift + колесо — повернуть" +
                                       (_body.Thing.Stands ? "" : ", Ctrl + колесо — наклонить") + ". Esc — вернуть на место";

        /// <summary>The point the hand should be at for the pointer: over the surface there.</summary>
        private Vector3 Over(Point p)
        {
            var c = _w._view.Camera;
            var now = (p, c.Position, c.Yaw, c.Pitch, c.Distance);
            if (now != _seen)
            {
                _seen = now;
                var (o, dir) = _w._view.RayAt(p);
                _under = _w._world.Pick(o, dir, i => !_own.Contains(i) && i.Layer is not (GhostLayer or "character" or StartRoom.OpponentLayer)) is { } hit ? hit.Point
                    : _w._view.PlaneAt(p, new Vector3(0, _start.Translation.Y, 0), Vector3.UnitY) ?? _start.Translation;
            }
            return _under + new Vector3(0, _live.HeldOver + _lift, 0);
        }

        /// <summary>Every frame: the camera may have moved, the thing turned.</summary>
        public void Follow()
        {
            float k = (float)Math.Max(0, 1 - _gone / NoPull);
            _live.MoveHand(Over(_last) + _off * k);
        }

        protected internal override void PointerMoved(Point p, KeyModifiers mods)
        {
            _gone += Math.Abs(p.X - _last.X) + Math.Abs(p.Y - _last.Y);
            _last = p;
            Follow();
        }

        protected internal override bool Wheel(float steps, KeyModifiers mods)
        {
            if (mods.HasFlag(KeyModifiers.Shift))
                _live.TurnHeld(Vector3.UnitY, steps * 15);
            else if (mods.HasFlag(KeyModifiers.Control))
                _live.TurnHeld(_w._view.Camera.Right, steps * 15);
            else
                _lift = Math.Clamp(_lift + steps * 10, 0, 400);
            RaiseUpdated();
            return true;
        }

        protected internal override void End(bool keep)
        {
            _live.Let();
            if (!keep)
            {
                // back to where it was taken: what it pushed away stays pushed
                _live.Return(_body.Thing, _start);
                PutMatrix(_body.Record, _body.Saved!);
                _w.ShowMatrix(_body.Record);
                _body.Saved = null;
            }
            _w._view.Redraw();
        }
    }

    // ---------------------------------------------------------------- time

    private void LiveTick()
    {
        if (_live is not { } live)
            return;
        float dt = (float)_liveClock.Elapsed.TotalSeconds;
        _liveClock.Restart();
        // something new stands in the level and its models have come: it becomes solid too
        if (_liveStale && (_builder?.Pending ?? 0) == 0 && live.Held == null)
        {
            _liveStale = false;
            AgainSolid();
        }
        if (_view.Tool is GrabTool grab)
            grab.Follow();
        AdvanceLive(live, dt);
    }

    private void AdvanceLive(LivePhysics live, float dt)
    {
        // whoever is awake at the start of the step may fall asleep in it: its last place counts too
        var awake = live.Moving.ToList();
        bool moves = live.Advance(dt);
        SoundOfBlows(live);
        foreach (var t in awake)
        {
            if (!_liveBodies.TryGetValue(t.Record, out var body))
                continue;
            var m = live.MatrixOf(t);
            if (m.Translation.Y < _liveCentres[0].Y - 3000)
            {
                Return(live, body);
                _status.Text = $"«{NameOfRecord(t.Record)}» упал в пустоту — возвращён на место.";
                continue;
            }
            body.Saved ??= SavedMatrix(t.Record);
            PutMatrix(t.Record, RfcMatrix.FromMatrix(m));
            if (body.Entry is LevelView.IBody standing)
                MoveBody(standing, body.Items);
            else
                foreach (var item in body.Items)
                    MoveItem(item, item.Local * m);
            MakeSolid(m.Translation);
        }
        if (awake.Count > 0)
        {
            _world.Touch();
            UpdateFields();
            _view.Redraw();
        }
        if (!moves && live.Held == null && _liveBodies.Values.Any(b => b.Saved != null))
            LiveFlush();
    }

    private void Return(LivePhysics live, LiveBody body)
    {
        if (body.Saved == null)
            return;
        PutMatrix(body.Record, body.Saved);
        body.Saved = null;
        live.Return(body.Thing, LevelDocument.MatrixOf(body.Record));
        ShowMatrix(body.Record);
    }

    /// <summary>Whatever moved becomes one edit of the level, where it is now (all is still, or something else is about to happen).</summary>
    private void LiveFlush()
    {
        if (_live is not { } live || _doc is not { } doc)
            return;
        var moved = new List<(LiveBody Body, Matrix4x4 To)>();
        foreach (var b in _liveBodies.Values.Where(b => b.Saved != null))
        {
            var to = live.MatrixOf(b.Thing);
            PutMatrix(b.Record, b.Saved!);
            b.Saved = null;
            var from = LevelDocument.MatrixOf(b.Record);
            // a breath is no move
            if (Vector3.Distance(from.Translation, to.Translation) < 0.3f && Vector3.Dot(Vector3.Normalize(new(from.M11, from.M12, from.M13)), Vector3.Normalize(new(to.M11, to.M12, to.M13))) > 0.9999f)
                ShowMatrix(b.Record);
            else
                moved.Add((b, to));
        }
        if (moved.Count == 0)
            return;
        var name = NameOfRecord(moved[0].Body.Record);
        _liveCommit = true;
        try
        {
            ManyEdits(doc, moved.Count == 1 ? $"Физика: «{name}»" : $"Физика: «{name}» и ещё {moved.Count - 1}", () =>
            {
                foreach (var (b, to) in moved.Where(x => doc.Contains(x.Body.Record)))
                    doc.Move(b.Record, to);
            });
        }
        finally
        {
            _liveCommit = false;
        }
        _status.Text = (moved.Count == 1 ? $"«{name}» {(moved[0].Body.Thing.Stands ? "стоит" : "лежит")} на новом месте" : $"Передвинуто: {ObjectsText(moved.Count)}") + ". Ctrl + Z — вернуть.";
    }

    /// <summary>The level changed by something else (undo, G, the library, a brush): what changed is made solid anew where it is now.</summary>
    private void LiveFollows(IReadOnlyList<LevelChange> changes)
    {
        if (_live is not { } live || _liveCommit)
            return;
        if (changes.Any(c => c.Record is RfcGridChunk))
        {
            // walls and floors are other pieces now
            RestartLive();
            return;
        }
        foreach (var c in changes)
        {
            live.Remove(c.Record);
            _liveBodies.Remove(c.Record);
            if (EntryOfRecord(c.Record) is { } entry)
                live.Remove(entry);
        }
        // what was added has no models yet: at the next tick, when they are there
        _liveStale = true;
        if (Program.SelfTestDir != null || changes.All(c => c.Kind == LevelChangeKind.Moved))
            AgainSolid();
    }

    /// <summary>The same places looked through once more: what was forgotten comes back as it is now.</summary>
    private void AgainSolid()
    {
        var places = _liveCentres.ToList();
        _liveCentres.Clear();
        foreach (var p in places)
            MakeSolid(p);
    }

    private void RestartLive()
    {
        var places = _liveCentres.ToList();
        _live?.Dispose();
        _live = new LivePhysics();
        _liveBodies.Clear();
        _liveCentres.Clear();
        foreach (var p in places)
            MakeSolid(p);
    }

    /// <summary>Time goes on by hand, without waiting (the self-test): at most so many seconds, until all is still.</summary>
    public float RunLive(float seconds)
    {
        float t = 0;
        while (_live is { } live && t < seconds)
        {
            if (_view.Tool is GrabTool grab)
                grab.Follow();
            else if (!live.Awake)
                break;
            AdvanceLive(live, LivePhysics.Step);
            t += LivePhysics.Step;
        }
        if (_live is { Awake: false, Held: null })
            LiveFlush();
        return t;
    }
}
