using System.Numerics;
using Avalonia.Threading;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Core.Physics;
using Eck.Editor.Render;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>
/// «Объекты → Уронить по физике (приближённо)» (ТЗ §10.2 «проверка падения», 0.9.31): the chosen objects fall onto
/// the level by the kit's own rigid-body calculation (<see cref="DropSimulation"/>: their collision spheres and centre
/// of mass, gravity, friction) and stay where they came to rest. The new places are one edit of the level (Ctrl + Z
/// undoes it), the fall is then played in the 3D view. It is an approximation, not the game's physics: the game moves
/// the objects itself after F5.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>What one object's drop came to (for the panel, the status line and the self-test).</summary>
    public sealed record DropOutcome(object Record, string Name, DropResult? Result, string? Skipped)
    {
        public bool Moved => Result is { Supported: true } && Skipped == null;
    }

    private DispatcherTimer? _dropTimer;
    private List<(object Record, DropResult Result)>? _dropPlaying;
    private int _dropFrame;
    private int _dropVersion;
    private LevelDocument? _dropDoc;

    /// <summary>The fall is being played in the view.</summary>
    public bool DropPlaying => _dropTimer != null;

    /// <summary>Some of the chosen can be dropped (their models have bodies).</summary>
    public bool CanDropSelected => SelectedRecords.Any(CanDrop);

    /// <summary>Whether «Уронить по физике» is offered for this record: an object of the level whose model has a body, none of it on links.</summary>
    private bool CanDrop(object record)
    {
        if (record is not (RfcObjectInstance or RfcPlacement))
            return false;
        var bodies = ItemsOfRecord(record).Select(i => PhysicsOf(i.Model)).OfType<(PhysicsModel Model, PhysicsBody[] Bodies)>().ToList();
        return bodies.Count > 0 && bodies.All(b => b.Bodies.All(x => x.Links.Count == 0));
    }

    private List<RenderItem> ItemsOfRecord(object record) =>
        EntryOfRecord(record) is { } entry ? _world.Items.Where(i => ReferenceEquals(i.Tag, entry)).ToList() : [];

    /// <summary>
    /// Drops the chosen objects (the lowest first, so the upper ones land on them) and moves them as one edit; plays
    /// the fall when <paramref name="play"/>. Returns what each of them came to.
    /// </summary>
    public List<DropOutcome> DropSelected(bool play = true)
    {
        StopDropPlay();
        var outcomes = new List<DropOutcome>();
        if (_doc is not { } doc)
        {
            _status.Text = "Уронить по физике: откройте уровень игры или стартовую комнату — ронять нечего.";
            return outcomes;
        }
        var records = SelectedRecords.Where(r => r is RfcObjectInstance or RfcPlacement).ToList();
        if (records.Count == 0)
        {
            _status.Text = "Уронить по физике: выберите предметы уровня (щелчок, Shift + щелчок, рамка) — существа и свет не роняются.";
            return outcomes;
        }
        var chosen = new HashSet<object>(records.Select(EntryOfRecord).OfType<object>(), ReferenceEqualityComparer.Instance);
        var obstacles = new List<(Vector3 Centre, float Radius)>();
        foreach (var record in records.OrderBy(r => LevelDocument.MatrixOf(r).Translation.Y))
        {
            string name = NameOfRecord(record) ?? "?";
            var start = LevelDocument.MatrixOf(record);
            var parts = new List<(PhysicsBody Body, Matrix4x4 ToRecord)>();
            foreach (var item in ItemsOfRecord(record))
            {
                if (PhysicsOf(item.Model) is not { } ph)
                    continue;
                int node = item.Part >= 0 && item.Part < item.Model.Parts.Count ? item.Model.Parts[item.Part].Node : -1;
                for (int b = 0; b < ph.Model.Parts.Count && b < ph.Bodies.Length; b++)
                {
                    var part = ph.Model.Parts[b];
                    if (node < 0 || part.NodeIndex == node)
                        parts.Add((ph.Bodies[b], part.NodeToModel * item.Local));
                }
            }
            if (parts.Count == 0)
            {
                outcomes.Add(new DropOutcome(record, name, null, "у модели нет физического тела — игра её не двигает"));
                continue;
            }
            var body = DropSimulation.BodyOf(parts, start, out string why);
            if (body == null)
            {
                outcomes.Add(new DropOutcome(record, name, null, why));
                continue;
            }
            var triangles = TrianglesUnder(body, chosen);
            var result = DropSimulation.Run(body, triangles, obstacles);
            if (!result.Supported)
            {
                outcomes.Add(new DropOutcome(record, name, result, $"под ним ничего нет на {DropSimulation.MaxFall / 100:0} м — оставлен на месте"));
                continue;
            }
            outcomes.Add(new DropOutcome(record, name, result, null));
            float scale = LevelDocument.ScaleOf(result.Final);
            obstacles.AddRange(body.Spheres.Select(s => (Vector3.Transform(s.Centre, result.Final), s.Radius * scale)));
        }
        var moved = outcomes.Where(o => o.Moved && LevelDocument.MatrixOf(o.Record) != o.Result!.Final).ToList();
        if (moved.Count > 0)
        {
            ManyEdits(doc, moved.Count == 1 ? $"Уронить по физике «{moved[0].Name}»" : $"Уронить по физике: {ObjectsText(moved.Count)}", () =>
            {
                foreach (var o in moved.Where(o => doc.Contains(o.Record)))
                    doc.Move(o.Record, o.Result!.Final);
            });
        }
        _status.Text = DropText(outcomes, moved.Count);
        Log.Info("drop", _status.Text);
        if (play && moved.Count > 0)
            StartDropPlay(moved.Select(o => (o.Record, o.Result!)).ToList(), doc);
        return outcomes;
    }

    private static string DropText(List<DropOutcome> outcomes, int moved)
    {
        var parts = new List<string>();
        foreach (var o in outcomes.Take(6))
        {
            if (o.Skipped != null)
                parts.Add($"«{o.Name}» — {o.Skipped}");
            else if (o.Result is { } r)
                parts.Add($"«{o.Name}» — {(r.Fell >= 0 ? "упал" : "поднят")} на {Math.Abs(r.Fell):0.#} см за {r.Seconds:0.0} с" + (r.Settled ? "" : ", к 6-й секунде ещё покачивался"));
        }
        if (outcomes.Count > 6)
            parts.Add($"и ещё {outcomes.Count - 6}");
        return $"Уронить по физике (приближённый расчёт комплекта, не игры): {string.Join("; ", parts)}." +
               (moved > 0 ? " Ctrl + Z — вернуть." : "");
    }

    /// <summary>
    /// The level's triangles a body can meet on its way down: of the visible models in a column round it (not the
    /// chosen objects themselves, not creatures and the character — they move).
    /// </summary>
    private List<DropTriangle> TrianglesUnder(DropBody body, HashSet<object> chosen)
    {
        float scale = LevelDocument.ScaleOf(body.Start);
        var centre = Vector3.Transform(body.CentreOfMass, body.Start);
        float reach = body.Spheres.Max(s => Vector3.Distance(s.Centre, body.CentreOfMass) + s.Radius) * scale + 150f;
        var min = new Vector3(centre.X - reach, centre.Y - DropSimulation.MaxFall - reach, centre.Z - reach);
        var max = new Vector3(centre.X + reach, centre.Y + reach, centre.Z + reach);
        var list = new List<DropTriangle>();
        foreach (var item in _world.Items)
        {
            if (!item.Visible || !_world.LayerVisible(item.Layer) || item.Layer is "character" or StartRoom.OpponentLayer ||
                item.Tag is LevelView.CreatureMarker || (item.Tag != null && chosen.Contains(item.Tag)))
                continue;
            var (bmin, bmax) = item.WorldBounds;
            if (bmax.X < min.X || bmin.X > max.X || bmax.Y < min.Y || bmin.Y > max.Y || bmax.Z < min.Z || bmin.Z > max.Z)
                continue;
            var tris = item.Model.Triangles;
            var owner = item.Model.TrianglePart;
            var world = item.World;
            for (int t = 0; t + 2 < tris.Length; t += 3)
            {
                if (item.Part >= 0 && owner[t / 3] != item.Part)
                    continue;
                var a = Vector3.Transform(tris[t], world);
                var b = Vector3.Transform(tris[t + 1], world);
                var c = Vector3.Transform(tris[t + 2], world);
                if (Math.Max(a.X, Math.Max(b.X, c.X)) < min.X || Math.Min(a.X, Math.Min(b.X, c.X)) > max.X ||
                    Math.Max(a.Y, Math.Max(b.Y, c.Y)) < min.Y || Math.Min(a.Y, Math.Min(b.Y, c.Y)) > max.Y ||
                    Math.Max(a.Z, Math.Max(b.Z, c.Z)) < min.Z || Math.Min(a.Z, Math.Min(b.Z, c.Z)) > max.Z)
                    continue;
                list.Add(new DropTriangle(a, b, c));
            }
        }
        return list;
    }

    /// <summary>The fall played in the view, 60 frames a second; the level already holds the end (any change of it stops the play).</summary>
    private void StartDropPlay(List<(object Record, DropResult Result)> drops, LevelDocument doc)
    {
        _dropPlaying = drops;
        _dropFrame = 0;
        _dropVersion = doc.Version;
        _dropDoc = doc;
        _dropTimer = new DispatcherTimer(TimeSpan.FromSeconds(1.0 / 60), DispatcherPriority.Render, (_, _) => DropTick());
        _dropTimer.Start();
        DropTick();
    }

    private void DropTick()
    {
        if (_dropPlaying is not { } drops || _doc is not { } doc || !ReferenceEquals(doc, _dropDoc) || doc.Version != _dropVersion)
        {
            StopDropPlay();
            return;
        }
        bool more = false;
        foreach (var (record, result) in drops)
        {
            if (!doc.Contains(record))
                continue;
            var frames = result.Frames;
            var m = frames[Math.Min(_dropFrame, frames.Count - 1)];
            more |= _dropFrame < frames.Count - 1;
            foreach (var item in ItemsOfRecord(record))
                MoveItem(item, item.Local * m);
        }
        _world.Touch();
        _view.Redraw();
        _dropFrame++;
        if (!more)
            StopDropPlay();
    }

    /// <summary>Ends the play: every object stands where the level says.</summary>
    private void StopDropPlay()
    {
        _dropTimer?.Stop();
        _dropTimer = null;
        _dropDoc = null;
        if (_dropPlaying is { } drops)
        {
            _dropPlaying = null;
            foreach (var (record, _) in drops)
            {
                if (_doc?.Contains(record) == true)
                    ShowMatrix(record);
            }
        }
    }
}
