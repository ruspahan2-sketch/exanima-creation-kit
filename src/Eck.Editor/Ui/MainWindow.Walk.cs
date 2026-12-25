using System.Numerics;
using Avalonia.Controls;
using Avalonia.Threading;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;

namespace Eck.Editor.Ui;

/// <summary>
/// «Вид → Где можно ходить» (0.9.48): the floor hatched where the game lets people walk — green where the character comes
/// from its place, yellow where one could stand but does not get to. The map is the game's own way to see a level
/// (<see cref="WalkMap"/>), with the heights the level gets on F5; it follows the edits.
/// </summary>
public sealed partial class MainWindow
{
    private static readonly Vector4 WalkGreen = new(0.30f, 0.95f, 0.45f, 0.50f), WalkGreenEdge = new(0.40f, 1.00f, 0.55f, 0.95f),
        WalkYellow = new(1.00f, 0.72f, 0.20f, 0.50f), WalkYellowEdge = new(1.00f, 0.80f, 0.30f, 0.95f);
    /// <summary>The hatching is drawn this far round the camera (columns of 30 cm), at most so many lines.</summary>
    private const int WalkAround = 130, MostWalkLines = 60_000;

    private MenuItem? _walkItem;
    private bool _walkShown;
    private int _walkTurn;
    private WalkArea? _walk;
    private (int X, int Z)? _walkCentre;

    /// <summary>The map shown now; null — off or being made (the self-test reads it).</summary>
    public WalkArea? Walk => _walkShown ? _walk : null;
    public bool WalkBusy { get; private set; }

    private MenuItem WalkMenuItem() => _walkItem = Ui.Check("Где можно ходить", false, ShowWalk);

    public void ShowWalk(bool on)
    {
        _walkShown = on;
        if (_walkItem != null)
            _walkItem.IsChecked = on;
        if (on)
        {
            _status.Text = "Где можно ходить: считаю…";
            RefreshWalk();
            return;
        }
        ForgetWalk();
        _view.Redraw();
    }

    private void ForgetWalk()
    {
        _walkTurn++;
        _walk = null;
        _walkCentre = null;
        WalkBusy = false;
        _world.WalkLines.Clear();
    }

    /// <summary>Makes the map anew for the level as it is now, off the UI thread; an edit meanwhile makes it start over.</summary>
    private void RefreshWalk()
    {
        if (!_walkShown || _level is not { } level || _game is not { } game)
            return;
        int turn = ++_walkTurn;
        var data = level.File is { } file ? RfcWriter.Write(_doc?.File ?? file) : null;
        if (data == null)
            return;
        var source = level.IsStartRoom ? level.Path : level.Facility != null ? StartRoomLevel.ProjectSource : level.Path;
        var from = new List<Vector3>();
        if (_characterPoint is { } who)
            from.Add(who.Feet);
        else
            from.AddRange(level.Creatures.Select(c => c.Position));
        // the ground as it is now, when it is not the game's
        var ground = _doc is { Ground: { } land } doc && doc.GroundChanges().Length > 0 ? land.Write() : null;
        WalkBusy = true;
        // edits come in bursts (a slider, a drag): the last of them counts
        DispatcherTimer.RunOnce(() =>
        {
            if (turn != _walkTurn)
                return;
            Task.Run(() => WalkArea.Of(game, RfcReader.Parse(data), source,
                name => game.FurniturePath(name) is { Package: GameData.OwnModels } own && game.FindEntry(own) != null ? game.ReadModel(own) : null, from, ground))
                .ContinueWith(t => Dispatcher.UIThread.Post(() =>
                {
                    if (turn != _walkTurn || !_walkShown)
                        return;
                    WalkBusy = false;
                    if (t.Exception?.GetBaseException() is { } ex)
                    {
                        _status.Text = "Где можно ходить — не посчитано: " + ex.Message;
                        Log.Error("walk", "Карта проходимости не посчитана", ex);
                        return;
                    }
                    bool first = _walk == null;
                    _walk = t.Result;
                    _walkCentre = null;
                    DrawWalk();
                    _view.Redraw();
                    if (first)
                        _status.Text = WalkText(t.Result);
                }));
        }, TimeSpan.FromMilliseconds(120));
    }

    private string WalkText(WalkArea walk)
    {
        var (all, reached) = walk.Metres();
        return $"Где можно ходить: зелёное — {(_characterPoint != null ? "сюда персонаж дойдёт от своего места" : "сюда дойдут существа уровня")} ({reached:N0} м²), " +
               $"жёлтое — встать можно, но не дойти ({all - reached:N0} м²). Шаг вверх — до {WalkMap.StepUp * WalkMap.Step} см; ходить в этом уровне можно до {walk.Heights.Walkable} см" +
               (walk.Heights != walk.Was ? $" (в игру он пойдёт выше: было {walk.Was.Walkable})" : "") + ". Без штриховки — не пройти. Двери считаются открытыми, вещи — не в счёт.";
    }

    /// <summary>The hatching follows the camera: called with every frame, draws anew when it has gone far.</summary>
    private void FollowWalk()
    {
        if (!_walkShown || _walk is not { } walk)
            return;
        var (x, z) = WalkCentre(walk);
        if (_walkCentre is { } c && Math.Abs(c.X - x) < WalkAround / 4 && Math.Abs(c.Z - z) < WalkAround / 4)
            return;
        DrawWalk();
        _view.Redraw();
    }

    private (int X, int Z) WalkCentre(WalkArea walk)
    {
        // where the camera looks at the ground, not under the camera itself
        var camera = _view.Camera;
        var ahead = camera.Position + camera.Forward * MathF.Min(camera.Forward.Y < -0.05f ? camera.Position.Y / -camera.Forward.Y : 600f, 2000f);
        return walk.Map.ColumnOf(ahead.X, ahead.Z);
    }

    private void DrawWalk()
    {
        var lines = _world.WalkLines;
        lines.Clear();
        if (!_walkShown || _walk is not { } walk)
            return;
        var map = walk.Map;
        var (cx, cz) = WalkCentre(walk);
        _walkCentre = (cx, cz);
        int x0 = Math.Max(1, cx - WalkAround), x1 = Math.Min(map.Width - 2, cx + WalkAround), z0 = Math.Max(1, cz - WalkAround), z1 = Math.Min(map.Height - 2, cz + WalkAround);
        const float half = WalkMap.Cell / 2f, over = 5f;
        bool Stands(int x, int z, int layer) => map.Top(x, z, layer) is not 0 and not WalkMap.Closed;
        // a layer of the next column one goes over to without a step, −1 — none
        int Next(int top, int x, int z, bool reached)
        {
            for (int layer = 0; layer < 2; layer++)
                if (Stands(x, z, layer) && Math.Abs(map.Top(x, z, layer) - top) <= WalkMap.StepUp && walk.Reached[(z * map.Width + x) * 2 + layer] == reached)
                    return layer;
            return -1;
        }
        for (int z = z0; z <= z1 && lines.Count < MostWalkLines; z++)
            for (int x = x0; x <= x1; x++)
                for (int layer = 0; layer < 2; layer++)
                {
                    if (!Stands(x, z, layer))
                        continue;
                    int top = map.Top(x, z, layer);
                    bool reached = walk.Reached[(z * map.Width + x) * 2 + layer];
                    var c = map.Centre(x, z);
                    float y = map.HeightOf(top) + over;
                    if (z % 2 == 0)
                    {
                        // the hatching: a long line while the floor goes on level, piece by piece over stairs
                        int next = Next(top, x + 1, z, reached);
                        bool begins = Next(top, x - 1, z, reached) is var before && (before < 0 || map.Top(x - 1, z, before) != top);
                        if (next >= 0 && map.Top(x + 1, z, next) != top)
                            lines.Add((new Vector3(c.X, y, c.Y), new Vector3(c.X + WalkMap.Cell, map.HeightOf(map.Top(x + 1, z, next)) + over, c.Y), reached ? WalkGreen : WalkYellow));
                        if (begins || x == x0)
                        {
                            int end = x;
                            while (end < x1 && Next(top, end + 1, z, reached) is >= 0 and var l && map.Top(end + 1, z, l) == top)
                                end++;
                            lines.Add((new Vector3(c.X - (Next(top, x - 1, z, reached) < 0 ? half : 0), y, c.Y),
                                new Vector3(map.Centre(end, z).X + (Next(top, end + 1, z, reached) < 0 ? half : 0), y, c.Y), reached ? WalkGreen : WalkYellow));
                        }
                    }
                    var edge = reached ? WalkGreenEdge : WalkYellowEdge;
                    if (Next(top, x - 1, z, reached) < 0)
                        lines.Add((new Vector3(c.X - half, y, c.Y - half), new Vector3(c.X - half, y, c.Y + half), edge));
                    if (Next(top, x + 1, z, reached) < 0)
                        lines.Add((new Vector3(c.X + half, y, c.Y - half), new Vector3(c.X + half, y, c.Y + half), edge));
                    if (Next(top, x, z - 1, reached) < 0)
                        lines.Add((new Vector3(c.X - half, y, c.Y - half), new Vector3(c.X + half, y, c.Y - half), edge));
                    if (Next(top, x, z + 1, reached) < 0)
                        lines.Add((new Vector3(c.X - half, y, c.Y + half), new Vector3(c.X + half, y, c.Y + half), edge));
                }
    }
}
