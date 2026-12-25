using System.Numerics;
using Avalonia.Threading;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Playtest;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>
/// The runtime module of the game started by F5 (ТЗ §14, <see cref="RuntimeModule"/>): while the game runs, its log
/// (<c>Userdata\eck_runtime.log</c> of the copy) is read twice a second and the player shows in the 3D view as a mark
/// over everything — when the open scene is the level the new game began in (the start room, the test level, or the
/// level put in place of exanima01). After a passage into another level of the game the mark is not shown right: the
/// module does not know the level.
/// </summary>
public sealed partial class MainWindow
{
    private RuntimeLogTail? _runtimeTail;
    private DispatcherTimer? _runtimeTimer;
    /// <summary>Where the new game began: "room", "facility" or "level" (<see cref="_runtimeLevel"/>).</summary>
    private string _runtimeStart = "";
    private AssetPath _runtimeLevel;
    private bool _runtimeTold;

    private static readonly Vector4 LiveMark = new(1f, 0.78f, 0.1f, 1f);

    /// <summary>The player's position in the running game (null: no module, no character now, or the game closed).</summary>
    public Vector3? LivePlayer => _runtimeTail?.State is { HasPlayer: true, Position: { } p } ? p : null;

    /// <summary>What the module of the running (or last) game told; null when F5 started the game without it.</summary>
    public RuntimeLogState? RuntimeState => _runtimeTail?.State;

    /// <summary>Whether the player's mark is in the view now.</summary>
    public bool LivePlayerShown => _world.LiveLines.Count > 0;

    /// <summary>Starts reading the module's log of the copy (F5 with the module; <paramref name="start"/> as in <see cref="_runtimeStart"/>).</summary>
    public void WatchRuntime(string copy, string start, AssetPath level)
    {
        StopRuntimeTimer();
        _runtimeTail = new RuntimeLogTail(RuntimeLog.PathOf(copy));
        _runtimeStart = start;
        _runtimeLevel = level;
        _runtimeTold = false;
        _runtimeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _runtimeTimer.Tick += (_, _) => RuntimeTick();
        _runtimeTimer.Start();
    }

    /// <summary>One read of the module's log (the timer; the self-test calls it directly).</summary>
    public void RuntimeTick()
    {
        if (_runtimeTail is not { } tail)
            return;
        tail.ReadNew(out bool changed);
        var s = tail.State;
        if (!_runtimeTold && s.On != null)
        {
            _runtimeTold = true;
            if (s.On == true)
                Log.Info("runtime", $"Модуль игры включился: код игры сверен в {s.SitesChecked} местах; позиция персонажа — оранжевая метка в 3D-виде " +
                                    "(когда открыт уровень, где началась игра). «Игра → Камера к персонажу из игры» — показать его.");
            else
                Log.Warn("runtime", s.Summary());
        }
        bool show = LivePlayer != null && LiveLevelOpen();
        if (changed || show != LivePlayerShown)
            DrawLivePlayer();
    }

    /// <summary>The game closed: the last lines of the log, the mark goes; returns the module's summary (null without it).</summary>
    public string? FinishRuntime()
    {
        StopRuntimeTimer();
        if (_runtimeTail is not { } tail)
            return null;
        tail.ReadNew();
        var summary = tail.State.Summary();
        _runtimeStart = "";
        _world.LiveLines.Clear();
        _world.Touch();
        _view.Redraw();
        return summary;
    }

    private void StopRuntimeTimer()
    {
        _runtimeTimer?.Stop();
        _runtimeTimer = null;
    }

    /// <summary>For the self-test: how F5 would name the open scene's start (<see cref="WatchRuntime"/>) and the floor point under the view's middle.</summary>
    public (string Start, AssetPath Level, Vector3 Point) RuntimeHere() =>
        StartRoomOpen ? ("room", default, DropPoint()) : FacilityOpen ? ("facility", default, DropPoint()) : ("level", _doc?.Source ?? default, DropPoint());

    /// <summary>Whether the open scene is the level the game began in.</summary>
    private bool LiveLevelOpen() => _runtimeStart switch
    {
        "room" => StartRoomOpen,
        "facility" => FacilityOpen,
        "level" => _doc != null && !StartRoomOpen && !FacilityOpen && LevelView.SamePath(_doc.Source, _runtimeLevel),
        _ => false,
    };

    /// <summary>The mark: a ring at the body's height, a cross in it and a post down to the floor and above the head.</summary>
    private void DrawLivePlayer()
    {
        var lines = _world.LiveLines;
        lines.Clear();
        if (LivePlayer is { } p && LiveLevelOpen())
        {
            const int segments = 24;
            const float r = 40f;
            for (int i = 0; i < segments; i++)
            {
                float a = 2 * MathF.PI * i / segments, b = 2 * MathF.PI * (i + 1) / segments;
                lines.Add((p + new Vector3(MathF.Cos(a) * r, 0, MathF.Sin(a) * r), p + new Vector3(MathF.Cos(b) * r, 0, MathF.Sin(b) * r), LiveMark));
            }
            lines.Add((p - Vector3.UnitX * r, p + Vector3.UnitX * r, LiveMark));
            lines.Add((p - Vector3.UnitZ * r, p + Vector3.UnitZ * r, LiveMark));
            // the position is the body's middle (about 96 cm above the floor standing, 17 lying): the post spans the body
            lines.Add((p - Vector3.UnitY * 100, p + Vector3.UnitY * 90, LiveMark));
            var head = p + Vector3.UnitY * 90;
            lines.Add((head, head + new Vector3(15, -20, 0), LiveMark));
            lines.Add((head, head + new Vector3(-15, -20, 0), LiveMark));
        }
        _world.Touch();
        _view.Redraw();
    }

    /// <summary>«Игра → Камера к персонажу из игры»: the view frames the player of the running game.</summary>
    public bool FrameLivePlayer()
    {
        if (_runtimeTail == null || _runtimeStart.Length == 0)
        {
            _status.Text = "Игра с модулем не запущена: F5 с галочкой «Персонаж игры в 3D-виде» (только версия игры 0.9.5.2g).";
            return false;
        }
        if (_runtimeTail.State.On == false)
        {
            _status.Text = _runtimeTail.State.Summary();
            return false;
        }
        if (LivePlayer is not { } p)
        {
            _status.Text = "Персонажа в игре сейчас нет (загрузка или меню) — попробуйте чуть позже.";
            return false;
        }
        if (!LiveLevelOpen())
        {
            _status.Text = $"Персонаж в игре — ({p.X:0}, {p.Y:0}, {p.Z:0}); откройте уровень, где началась игра, чтобы увидеть метку.";
            return false;
        }
        _view.Frame(p - new Vector3(80, 100, 80), p + new Vector3(80, 90, 80), keepAngle: true);
        _status.Text = $"Персонаж в игре — ({p.X:0}, {p.Y:0}, {p.Z:0}) см.";
        return true;
    }
}
