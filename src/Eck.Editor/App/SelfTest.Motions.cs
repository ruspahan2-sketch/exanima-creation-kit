using System.Numerics;
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Eck.Core.Abilities;
using Eck.Core.Characters;
using Eck.Core.Export;
using Eck.Core.Mods;
using Eck.Core.Motions;
using Eck.Core.Projects;
using Eck.Editor.Ui;

namespace Eck.Editor.App;

/// <summary>
/// Movements of the project's own (0.9.63, the user's point 25): one of the kit's looked at, put right, a technique made of it, one out of a file through Blender, the ready
/// techniques, what F5 and the mod get. In a project of its own.
/// </summary>
public sealed partial class SelfTest
{
    private async Task MotionChecks()
    {
        if (_window.Game is not { } game)
        {
            Check("свои движения", false, "игра не открыта");
            return;
        }
        var before = _window.Project;
        var project = EckProject.Create(Path.Combine(_dir, "projects", "Движения"), "Движения", game.Install);
        _window.UseProject(project);
        if (_window.ShowMotions() is not { } w)
        {
            Check("свои движения", false, "окно не открылось");
            return;
        }
        await Frames(3);
        T? Field<T>(string tag) where T : Control => w.GetLogicalDescendants().OfType<T>().FirstOrDefault(c => Equals(c.Tag, tag));
        Button Press(Window of, string text) => of.GetLogicalDescendants().OfType<Button>().First(b => Equals(b.Content, text));
        var body = MotionImport.Body(game);

        // 1. one of the kit's: known by itself — he stands, the right foot strikes; the mannequin goes, orange while it strikes
        var kick = w.AddReady("kick");
        await Until(() => w.View.Drawn > 3, 10);
        int Orange(byte[] p) => Enumerable.Range(0, p.Length / 4).Count(i => p[i * 4] > 150 && p[i * 4] > p[i * 4 + 2] * 1.7f);
        w.View.Hold(10);
        int drawn = w.View.Drawn;
        await Until(() => w.View.Drawn > drawn, 10);
        var still = w.View.Picture;
        w.View.Hold(kick?.Motion.StrikeFrom + 6 ?? 0);
        drawn = w.View.Drawn;
        await Until(() => w.View.Drawn > drawn, 10);
        await Frames(2);
        var blow = w.View.Picture;
        PlainShot(w, "window_motions.png");
        Check("«Свои движения → Готовое → Удар ногой»: в проекте, комплект сам нашёл — стоя, бьёт правая нога; человечек двигается, нога оранжевая, пока бьёт",
            kick is { Motion: { Lies: false, Strike: MotionBody.RightFoot } } && File.Exists(MotionEdits.PathOf(project, kick.Motion)) && Orange(still) < 60 && Orange(blow) > 200 && !still.AsSpan().SequenceEqual(blow),
            $"{(kick == null ? "нет" : MotionFacts.Say(kick.Motion, kick.Clip))}; оранжевого {Orange(still)} → {Orange(blow)}, картинок {w.View.Drawn}; {w.StateText}");
        if (kick == null)
            return;

        // 2. put right: the first frame from the field, the name; the file has it, Ctrl+Z brings it back
        int first = kick.Motion.First;
        if (Field<NumericUpDown>("motion-first") is { } box)
        {
            box.Focus();
            box.Value = first + 5;
            w.View.Focus();
        }
        await Until(() => w.Motion!.Motion.First == first + 5, 5);
        w.Edit(m => m.Name = "Вертушка");
        await Frames(2);
        var kept = MotionEdits.Load(project).First(l => l.Motion.Id == kick.Motion.Id).Motion;
        w.Undo();
        w.Undo();
        await Frames(2);
        Check("первый кадр — из поля, название — в файле проекта сразу; Ctrl+Z вернул и то и другое",
            kept.First == first + 5 && kept.Name == "Вертушка" && w.Motion!.Motion.First == first && w.Motion.Motion.Name != "Вертушка", $"в файле {kept.First}, «{kept.Name}»; теперь {w.Motion!.Motion.First}, «{w.Motion.Motion.Name}»");

        // 3. a technique of it: Alt and the left button, the picture of the movement for an icon, whom the leg touches is hurt
        Press(w, "Сделать приём").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Frames(6);
        var abilities = _window.ShowAbilities()!;
        var a = abilities.Ability;
        var film = a?.Nodes.FirstOrDefault(n => n.Kind == MotionEdits.Block);
        PlainShot(abilities, "window_technique.png");
        Check("«Сделать приём»: способность по Alt + ЛКМ с этим движением, значок — поза удара, путь «задел» ведёт к урону и толчку; замечаний нет",
            a is { By: AbilityStart.AltClick, OnBar: false, Slot: 0 } && film != null && LevelRef.Of(film.Text(MotionEdits.Param)).Id == kick.Motion.Id && film.Next == 0 && a.Node(film.Other) != null &&
            AbilityEdits.Picture(project, a) is { Length: > 5000 } && abilities.ProblemsText == "Замечаний нет.",
            $"{a?.By}, блоков {a?.Nodes.Count}, значок {a?.Icon}; «{abilities.ProblemsText}»; {abilities.StateText}");
        if (a != null)
        {
            abilities.ChooseNode(film!.Id);
            await Frames(2);
            PlainShot(abilities, "window_technique_block.png");
        }
        // renamed: the block that plays it says so, and the window of movements knows who plays it
        w.Edit(m => m.Name = "Вертушка");
        await Frames(4);
        var called = AbilityEdits.Load(project).SelectMany(x => x.Nodes).FirstOrDefault(n => n.Kind == MotionEdits.Block)?.Text(MotionEdits.Param);
        bool users = w.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text?.StartsWith("Его играют: «") == true);
        Check("движение переименовано — блок зовёт его так же; в окне движений видно, кто его играет", called?.EndsWith(" Вертушка") == true && users, $"«{called}», видно {users}");

        // 4. the ready ability «Подъём прыжком» brings its movement into the project
        var rise = abilities.New(AbilityTemplates.All.First(t => t.Key == "kipup"));
        await Frames(4);
        Check("«＋ Новая способность → Подъём прыжком»: движение пришло в проект вместе с ней, срабатывает, когда сбили с ног",
            rise is { By: AbilityStart.Fallen } && MotionEdits.Load(project).Any(l => l.Motion is { Lies: true }) && w.Motions.Count == 2 && !AbilityEdits.Problems(rise).Any(p => p.Fatal),
            $"движений в проекте {MotionEdits.Load(project).Count}, в окне {w.Motions.Count}; {string.Join("; ", rise == null ? [] : AbilityEdits.Problems(rise).Select(p => p.Text))}");

        // 5. out of a file: the game's own kick, written for Blender by the kit, comes back as it was
        var file = Path.Combine(_dir, "game_kick.glb");
        var own = HumanoidMotions.Load(game)!;
        var race = RaceTable.Load(game)[1];
        var slot = AnimationExport.MotionsOf(own, race.MotionSet).FirstOrDefault(m => m.Name == "Kick");
        if (BlenderApp.Find() == null)
            Check("движение из файла: Блендера на этом компьютере нет — проверить нечем", true, "");
        else if (slot == null)
            Check("движение из файла", false, "у человека нет движения Kick");
        else
        {
            AnimationExport.Save(game, 1, file, [slot]);
            var made = await w.Add(file);
            await Frames(3);
            float worst = float.MaxValue;
            string where = "";
            if (made != null)
            {
                worst = 0;
                var start = slot.Motion.Keys[0];
                foreach (var key in slot.Motion.Keys)
                {
                    var real = BodyPose.Pose(body.Skeleton.Rest, body.Skeleton.Parent, key);
                    var at = body.Places(made.Clip.At((key.Time - start.Time) / 100 * made.Clip.Fps));
                    // (the floor may have been raised a little under the soles: the places are compared from the pelvis; a foot that strikes makes 16 cm between two frames
                    // of the file, and the keys of the game stand between them)
                    for (int b = 1; b <= MotionClip.Bones; b++)
                        if (Vector3.Distance(real[b].Translation - real[1].Translation, at[b - 1] - at[0]) is var off && off > worst)
                            (worst, where) = (off, $"кость {b}, время {key.Time - start.Time}");
                }
            }
            Check("движение игры, отданное в Блендер, вернулось из файла тем же: позы сошлись до сантиметров",
                made != null && worst < 5 && made.Clip.Frames.Count > 10 && w.Motion?.Motion.Id == made.Motion.Id,
                $"{(made == null ? "не взято" : $"{made.Clip.Frames.Count} кадров, {MotionFacts.Say(made.Motion, made.Clip)}")}; расходятся на {worst:0.0} см ({where}); {w.StateText}");
        }
        var wrong = await w.Add(Path.Combine(_dir, "нет такого.fbx"));
        Check("файл, которого нет, — слова, почему движение не взято, и всё на месте", wrong == null && w.StateText.StartsWith("Движение не взято: файла нет") && !w.Reading, w.StateText);

        // 6. what the game and a player get
        var problems = new List<string>();
        var ready = AbilityEdits.Ready(AbilityEdits.Load(project), problems);
        var files = MotionEdits.With(AbilityEdits.Files(ready, test: true), game, project, problems);
        var text = files == null ? "" : Encoding.Latin1.GetString(files[AbilityEdits.ModuleFile]);
        var clips = files?.GetValueOrDefault(MotionEdits.ModuleFile);
        var forPlayers = AbilityEdits.Files(ready) is { } f ? Encoding.Latin1.GetString(f[AbilityEdits.ModuleFile]) : "";
        var mod = ModBuilder.Collect(game, project);
        var path = Path.Combine(_dir, "motions.eckmod");
        ModBuilder.Build(game, project.Id, new ModInfo("Приёмы", "", "1.0", ""), mod, path);
        var plan = ModInstaller.Plan(game, [ModPackage.Open(path)]);
        Check("F5: модулю игры — оба движения и «by 1», «by 3»; в пробной игре приёмы известны сразу, в моде их изучают; мод несёт движения",
            problems.Count == 0 && clips != null && BitConverter.ToInt32(clips, 4) == 2 && text.Contains(" grant 1 creatures 6000 by 1") && text.Contains(" by 3") && forPlayers.Contains(" grant 0 creatures 6000 by 1") &&
            mod.Motions.Count == 2 && plan.CanInstall && plan.Motions.Count == 2 && plan.Lines.Any(l => l.Contains("свои движения (2)")),
            $"замечаний {problems.Count} {problems.FirstOrDefault()}, клипов {(clips == null ? 0 : BitConverter.ToInt32(clips, 4))}, в моде {mod.Motions.Count}, ставится {plan.CanInstall} {plan.Problems.FirstOrDefault()}");

        // 7. gone from the project: the kit has its own kick all the same; a movement nobody has — the block says what it lacks
        w.Choose(kick.Motion.Id);
        Press(w, "Удалить").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Frames(4);
        abilities.Choose(a!.Identity);
        await Frames(2);
        string still2 = abilities.ProblemsText;
        abilities.Edit(x => x.Nodes.First(n => n.Kind == MotionEdits.Block).SetText(MotionEdits.Param, "80000001 Пропавшее"));
        await Frames(2);
        Check("движение комплекта удалено из проекта — приём играет его же; движения нет нигде — способность говорит, чего ей не хватает",
            MotionEdits.Load(project).All(l => l.Motion.Id != kick.Motion.Id) && still2 == "Замечаний нет." && abilities.ProblemsText.Contains("Движения «Пропавшее» в проекте нет"), $"«{still2}» → «{abilities.ProblemsText}»; {w.StateText}");
        abilities.Undo();

        // 8. the moves of close combat the kit brings (0.9.77, the user's points 76, 77): in the list without a file; changed — the project's own; off — not in the game; back as they were
        await Frames(2);
        int moves = abilities.Moves.Count;
        var sweep = KitMoves.All.First(m => m.Key == "sweep").Ability;
        abilities.Choose(sweep.Identity);
        await Frames(4);
        PlainShot(abilities, "window_move.png");
        bool asKit = abilities.Ability is { IsMove: true, By: AbilityStart.AltCrouchClick } && AbilityEdits.Load(project).All(x => !AbilityEdits.Same(x.Identity, sweep.Identity)) && abilities.ProblemsText == "Замечаний нет.";
        Press(abilities, "Выключить").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Frames(2);
        bool gone = project.MovesOff is ["sweep"] && EckProject.Load(project.Directory).MovesOff is ["sweep"] && KitMoves.Of(project, AbilityEdits.Load(project)).All(x => !AbilityEdits.Same(x.Identity, sweep.Identity));
        Press(abilities, "Включить").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Frames(2);
        bool on = project.MovesOff == null;
        abilities.Edit(x => x.Name = "Косарь");
        await Frames(2);
        bool mine = File.Exists(AbilityEdits.PathOf(project, sweep)) && abilities.Ability?.Name == "Косарь" && abilities.Moves.Count == moves - 1 && AbilityEdits.Load(project).Any(x => x.Name == "Косарь");
        Press(abilities, "Как в комплекте").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Frames(2);
        // (the project's own kick and leap take the places of the kit's)
        Check("приёмы ближнего боя комплекта стоят в списке без файлов; «Выключить» и «Включить» — в проекте, правка делает приём своим, «Как в комплекте» возвращает",
            moves == KitMoves.All.Count - 2 && asKit && gone && on && mine && abilities.Moves.Count == moves && !File.Exists(AbilityEdits.PathOf(project, sweep)) && abilities.Ability?.Name == sweep.Name,
            $"приёмов {moves}, как в комплекте {asKit}, выключен {gone}, включён {on}, свой {mine}, снова {abilities.Moves.Count}, «{abilities.Ability?.Name}»; {abilities.StateText}");
        // a series in the window of movements: two blows, the second one added and taken away
        var combo = w.AddReady("synced");
        await Frames(4);
        PlainShot(w, "window_series.png");
        w.Edit(m => m.SetStrike(2, t => (t.Bone, t.From, t.To) = (MotionBody.LeftHand, 36, 40)));
        await Frames(2);
        int three = w.Motion!.Motion.Strikes.Count;
        bool fine = MotionEdits.Problem(w.Motion) == null;
        w.Edit(m => m.SetStrike(1, t => t.Bone = 0));
        await Frames(2);
        Check("связка ударов: у движения их несколько, удар добавляется и убирается, остальные остаются на своих местах",
            combo?.Motion.Strikes.Count == 2 && three == 3 && fine && w.Motion.Motion.Strikes.Select(t => t.From).SequenceEqual([16, 36]), $"{combo?.Motion.Strikes.Count} → {three} → {w.Motion.Motion.Strikes.Count}; {w.StateText}");
        w.Close();
        abilities.Close();
        if (before != null)
            _window.UseProject(before);
        await Frames(2);
    }
}
