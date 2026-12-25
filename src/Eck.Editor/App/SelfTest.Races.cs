using Avalonia.Controls;
using Avalonia.LogicalTree;
using Eck.Core.Characters;
using Eck.Core.Mods;
using Eck.Core.Playtest;
using Eck.Editor.Scene;

namespace Eck.Editor.App;

/// <summary>
/// «Расы» (spec §6, 0.9.44): the race of a chosen creature in its properties, its window with bars against the human's,
/// a speed and a health typed there — in the project's file, in the races.rdb of the test copy and of the mod; the
/// store of the code that would put its own health over an ogre's switched off in the copy's exe; everything back.
/// </summary>
public sealed partial class SelfTest
{
    private async Task RaceChecks()
    {
        if (_window.Project is not { } project || _window.Game is not { } game)
        {
            Check("«Расы»", false, "нет проекта или игры");
            return;
        }
        var part = _window.World.Items.FirstOrDefault(i => i.Visible && i.Tag is LevelView.CreatureMarker { Look: not null, Record: not null });
        _window.Select(part);
        await Frames(2);
        var line = _window.PropertyLines.OfType<TextBlock>().FirstOrDefault(t => Equals(t.Tag, "creature-race"))?.Text ?? "";
        var marker = part?.Tag as LevelView.CreatureMarker;
        var open = _window.PropertyLines.OfType<Button>().FirstOrDefault(b => Equals(b.Content, "Характеристики расы…"));
        open?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Frames(4);
        var w = _window.ShowRaces();
        Check("раса существа в свойствах, «Характеристики расы…» открывает окно «Расы» на ней: 18 рас, 13 чисел полосами против человека",
            line.StartsWith("Раса: ") && open != null && w != null && w.Races.Count == 18 && w.Chosen.Id == marker?.Look?.RaceId && w.Bars.Count == RaceStats.Fields.Count &&
            w.Bars.Values.All(b => b.Max > 0 && b.Mark >= 0),
            $"«{line}»; рас {w?.Races.Count}, показана «{w?.Chosen.Title}», полос {w?.Bars.Count}");
        if (w == null)
            return;

        T? Field<T>(string tag) where T : Control => w.GetLogicalDescendants().OfType<T>().FirstOrDefault(c => Equals(c.Tag, tag));
        w.Choose(2);
        await Frames(1);
        if (Field<NumericUpDown>("race-run") is { } run)
            run.Value = 6;
        await Until(() => w.Edits.Get(2, "run") == 6, 5);
        await Frames(2);
        var file = project.ScenePath(RaceStats.File);
        var mod = RaceStats.Build(game, project, withExe: false).SingleOrDefault();
        var inMod = mod == null ? null : RaceStats.Read(mod.Data).First(r => r.Id == 2);
        bool collected = ModBuilder.Collect(game, project).Levels.Any(l => l.Target.Equals(RaceStats.Target));
        Check("«Бег» скелета 6 м/с — сразу в проекте (characters/races.json), в races.rdb для копии и мода; полоса — цветом правки",
            File.Exists(file) && inMod?["run"] == 6 && inMod["health"] == 1 && collected && w.Bars["run"].Changed && !w.Bars["walk"].Changed && w.StateText.Contains("с модом"),
            $"файл {File.Exists(file)}, в моде бег {inMod?["run"]}; {w.StateText}");

        w.Choose(4);
        await Frames(1);
        if (Field<NumericUpDown>("race-health") is { } health)
            health.Value = 2;
        await Until(() => w.Edits.Get(4, "health") == 2, 5);
        await Frames(2);
        var patches = RaceStats.BuildPatches(project);
        var copy = RaceStats.Build(game, project, withExe: true).Single();
        PlainShot(w, "races_window.png");
        Check("«Здоровье» огра ×2: его задаёт код игры — в копии команда отключается (байты сходятся с exe игры), и в копии с модом тоже",
            patches.Count == 1 && ExePatching.Check(File.ReadAllBytes(game.Install.ExePath), patches) == null &&
            BitConverter.ToSingle(copy.Data, At(copy.Data, 4) + 0xe4) == 2 && w.StateText.Contains("с модом") &&
            ModNumbers.Of(project)?.Races?.Get(4, "health") == 2,
            $"правок exe {patches.Count}: {string.Join("; ", patches.Select(p => p.What))}; {w.StateText}");

        w.Choose(2);
        await Frames(1);
        w.SetNumber("run", null);
        w.Choose(4);
        w.SetNumber("health", null);
        await Frames(1);
        Check("числа обратно — файл characters/races.json убран, копии и моду править нечего",
            !File.Exists(file) && RaceStats.Build(game, project, withExe: true).Count == 0 && RaceStats.BuildPatches(project).Count == 0 && w.Edits.IsEmpty,
            $"файл {File.Exists(file)}; {w.StateText}");
        w.Close();
        await Frames(1);

        static int At(byte[] rdb, int race)
        {
            int index = BitConverter.ToInt32(rdb, 4);
            for (int e = 8; e < 8 + index; e += 16)
                if (BitConverter.ToInt32(rdb, e) == race)
                    return 8 + index + BitConverter.ToInt32(rdb, e + 8);
            return 0;
        }
    }
}
