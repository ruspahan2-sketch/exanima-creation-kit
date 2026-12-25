using System.Numerics;
using System.Text;
using Eck.Core.Abilities;
using Eck.Core.Assets;
using Eck.Core.Formats.Rdb;
using Eck.Core.Levels;
using Eck.Core.Mods;
using Eck.Core.Motions;
using Eck.Core.Playtest;
using Eck.Core.Powers;
using Eck.Core.Projects;
using Xunit;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>The kit's moves of close combat (0.9.77, the user's points 76, 77).</summary>
public class KitMoveTests(ITestOutputHelper output)
{
    [SkippableFact]
    public void Every_move_can_go_into_the_game_and_says_what_it_is_in_both_languages()
    {
        WholeKit.Require();
        Assert.Equal(KitMoves.All.Count, KitMoves.All.Select(m => m.Key).Distinct().Count());
        Assert.Equal(Enumerable.Range(KitMoves.FirstNumber, KitMoves.All.Count), KitMoves.All.Select(m => m.Ability.Number));
        foreach (var m in KitMoves.All)
        {
            var a = m.Ability;
            Assert.Empty(AbilityEdits.Problems(a));
            Assert.True(a.IsMove, a.Name);
            Assert.False(GameText.HasRussian(m.English + m.AboutEnglish + KitMoves.Keys(a).English));
            Assert.Null(GameText.Problem(m.English, AbilityEdits.NameMax, lines: false));
            Assert.Null(GameText.Problem(m.AboutEnglish, AbilityEdits.DescriptionMax, lines: true));
            Assert.True(KitMoves.IsAsKit(a) && !KitMoves.IsAsKit(new OwnAbility { Domain = a.Domain, Number = a.Number, Name = "Другой" }));
            Assert.Contains(m.MotionId, MotionEdits.UsedBy([a]));
        }
        // the user's words: Alt and the button — three of them, one at a time; two clicks — two, and one more while a foe strikes; the basic skill is known from the beginning
        Assert.Equal(["kick", "flykick", "backfist"], KitMoves.All.Where(m => m.Ability.By == AbilityStart.AltClick).Select(m => m.Key));
        Assert.Equal(["synced", "hook"], KitMoves.All.Where(m => m.Ability.By == AbilityStart.DoubleClick).Select(m => m.Key));
        Assert.Equal(["evade"], KitMoves.All.Where(m => m.Ability.Slot > 0).Select(m => m.Key));
        // with a weapon in his hand he does not strike with his fists, with a great one he does not kick
        Assert.All(KitMoves.All.Where(m => m.Key is "backfist" or "synced" or "hook" or "uppercut" or "counter" or "guard"), m => Assert.True(m.Ability.OnlyBareHands));
        Assert.All(KitMoves.All.Where(m => m.Key is "kick" or "flykick" or "sweep"), m => Assert.True(!m.Ability.OnlyBareHands && !m.Ability.WithTwoHanded));
    }

    [SkippableFact]
    public void What_is_of_the_body_is_learned_among_the_moves_and_magic_in_the_tree()
    {
        WholeKit.Require();
        OwnAbility Made(string key) => AbilityTemplates.All.First(t => t.Key == key).Make();
        Assert.All(new[] { "kick", "kipup", "adrenaline" }, k => Assert.True(Made(k).IsMove, k));
        Assert.All(new[] { "dash", "breath", "chain", "aura", "tough", "bolt", "tame", "empty" }, k => Assert.False(Made(k).IsMove, k));
        // the author's word goes before the kit's
        var kick = Made("kick");
        kick.Home = AbilityHome.Powers;
        Assert.False(kick.IsMove);
        var bolt = Made("bolt");
        bolt.Home = AbilityHome.CloseCombat;
        Assert.True(bolt.IsMove);
    }

    [SkippableFact]
    public void The_movements_of_the_moves_fit_the_body_and_strike_when_they_say()
    {
        WholeKit.Require();
        using var game = GameData.Open(RealGame.Require());
        var body = MotionImport.Body(game);
        foreach (var (key, _, _) in MotionEdits.Ready)
        {
            var l = MotionEdits.OfKit(key, body);
            output.WriteLine($"{key}: {MotionFacts.Say(l.Motion, l.Clip)}");
            Assert.Null(MotionEdits.Problem(l));
            var cut = MotionCut.Of(l.Clip, l.Motion, body);
            Assert.Equal(l.Motion.Strikes.Count, cut.Strikes.Count);
            foreach (var s in cut.Strikes)
            {
                Assert.InRange(s.Moment, s.From, s.To);
                // before him, not farther than a man can reach in a leap; a sweep goes low, everything else is for the body or the head
                Assert.InRange(s.Reach, 20, 230);
                Assert.InRange(s.High, key == "sweep" ? 15 : 70, key == "sweep" ? 60 : 175);
            }
            // left for right, and back again
            var turned = MotionCut.Of(l.Clip, l.Motion, body, mirrored: true);
            for (int i = 0; i < cut.Frames.Count; i += 7)
            {
                var (a, b) = (body.Places(cut.Frames[i]), body.Places(turned.Frames[i]));
                for (int bone = 1; bone <= MotionClip.Bones; bone++)
                    Assert.InRange(Vector3.Distance(a[bone - 1] with { X = -a[bone - 1].X }, b[MotionBody.Twin(bone) - 1]), 0, 0.6f);
                var back = body.Mirrored(turned.Frames[i]);
                Assert.All(Enumerable.Range(0, MotionClip.Bones), k => Assert.InRange(MathF.Abs(Quaternion.Dot(back.Turns[k], cut.Frames[i].Turns[k])), 0.9999f, 1.0001f));
            }
            Assert.Equal(cut.Strikes.Select(s => MotionBody.Twin(s.Bone)), turned.Strikes.Select(s => s.Bone));
        }
        // a series: the left and then the right, each with its own strength
        var combo = MotionCut.Of(MotionEdits.OfKit("synced", body).Clip, MotionEdits.OfKit("synced", body).Motion, body);
        Assert.Equal([MotionBody.LeftHand, MotionBody.RightHand], combo.Strikes.Select(s => s.Bone));
        Assert.True(combo.Strikes[0].Power < combo.Strikes[1].Power && combo.Strikes[0].To < combo.Strikes[1].From);
    }

    [SkippableFact]
    public void A_project_has_them_without_a_file_and_the_tree_of_powers_does_not()
    {
        WholeKit.Require();
        var install = RealGame.Require();
        using var game = GameData.Open(install);
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("Project"), "Бой", install);
        var (levels, problems) = (new List<BuiltLevel>(), new List<string>());
        var ready = AbilityEdits.AddTo(game, project, levels, problems);
        Assert.Empty(problems);
        Assert.Empty(levels);
        Assert.Equal(KitMoves.All.Select(m => m.Ability.Identity), ready.Select(a => a.Identity));
        Assert.False(Directory.Exists(project.ScenePath(AbilityEdits.Folder)));
        var files = AbilityEdits.WithIcons(MotionEdits.With(AbilityEdits.Files(ready, test: true), game, project, problems), game, ready, _ => null)!;
        Assert.Empty(problems);
        // the clips: each once, the roll both ways
        Assert.Equal(KitMoves.All.Count + 1, BitConverter.ToInt32(files[MotionEdits.ModuleFile], 4));
        // the icons in the order of the lines
        Assert.Equal((0x31564D45, KitMoves.All.Count, AbilityEdits.MoveIcon), (BitConverter.ToInt32(files[AbilityEdits.MovesFile], 0), BitConverter.ToInt32(files[AbilityEdits.MovesFile], 4), BitConverter.ToInt32(files[AbilityEdits.MovesFile], 8)));
        Assert.Equal(12 + KitMoves.All.Count * AbilityEdits.MoveIcon * AbilityEdits.MoveIcon * 4, files[AbilityEdits.MovesFile].Length);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var text = Encoding.GetEncoding(1251).GetString(files[AbilityEdits.ModuleFile]);
        var lines = text.Split('\n');
        Assert.Equal(KitMoves.All.Select((_, i) => $" move {i + 1}"), lines.Where(l => l.StartsWith("ability ")).Select(l => l[l.IndexOf(" move ", StringComparison.Ordinal)..]));
        Assert.Contains("name Подсечка", lines);
        Assert.Contains("nameen Leg Sweep", lines);
        Assert.Contains("key Alt + X + ЛКМ", lines);
        Assert.All(lines.Where(l => l.StartsWith("ability ")), l => Assert.Contains(" grant 1 ", l));
        // a player of a mod learns them himself, but for the basic one
        Assert.Single(Encoding.Latin1.GetString(AbilityEdits.Compile(ready)).Split('\n').Where(l => l.StartsWith("ability ") && l.Contains(" grant 1 ")));

        // the author's own technique with the same movement takes the place of the kit's, one he does not want is not there, one he has changed is his
        var mine = AbilityTemplates.All.First(x => x.Key == "kick").Make();
        mine.Name = "Spin kick";
        AbilityEdits.Save(project, mine);
        project.MovesOff = ["guard"];
        var changed = KitMoves.All.First(m => m.Key == "sweep").Ability.Clone();
        changed.Name = "Косарь";
        AbilityEdits.Save(project, changed);
        var own = AbilityEdits.Load(project);
        Assert.Equal(2, own.Count);
        var theirs = KitMoves.Of(project, own);
        Assert.Equal(KitMoves.All.Select(m => m.Key).Except(["kick", "guard", "sweep"]), theirs.Select(a => KitMoves.Find(a)!.Key));

        // a tree laid out before has a node of his technique: the game gets it without that node, and what hung on it hangs on what that one needed
        var tree = PowerTree.Parse(game.Read(PowerEdits.Target(PowerDomain.Force)));
        int nodes = tree.Nodes.Count;
        var node = AbilityEdits.Put(tree, mine);
        var child = tree.Nodes.First(n => n != tree.Nodes[0] && n != node && n.Links.Count > 0);
        Assert.True(tree.Link(child, node));
        Directory.CreateDirectory(Path.GetDirectoryName(PowerEdits.TreePath(project, PowerDomain.Force))!);
        File.WriteAllBytes(PowerEdits.TreePath(project, PowerDomain.Force), tree.Write());
        levels.Clear();
        AbilityEdits.AddTo(game, project, levels, problems);
        var built = PowerTree.Parse(levels.Single(l => l.Target.Equals(PowerEdits.Target(PowerDomain.Force))).Data);
        Assert.Equal(nodes, built.Nodes.Count);
        Assert.DoesNotContain(built.Nodes, n => AbilityEdits.IsOwn(n.Key.Value));
        Assert.DoesNotContain(levels, l => l.Target.Entry == PowerKey.IconAtlas(PowerDomain.Force));
    }

    [SkippableFact]
    public void A_mod_asks_for_them_and_the_installer_has_them()
    {
        WholeKit.Require();
        var install = RealGame.Require();
        using var game = GameData.Open(install);
        using var t = new TempDir();
        ModPackage Mod(string name, Action<EckProject> set)
        {
            var project = EckProject.Create(t.Sub(name), name, install);
            set(project);
            return ModPackage.Open(ModBuilder.Build(game, project.Id, new ModInfo(name), ModBuilder.Collect(game, project), t.Sub(name + ".eckmod")).File);
        }
        var one = Mod("Бой", p => p.ModMoves = true);
        Assert.Equal((ModManifest.MovesFormat, 0), (one.Manifest.Format, one.Manifest.Changes.Count));
        Assert.NotNull(one.Manifest.Moves);
        Assert.Contains(one.Lines, l => l.StartsWith("Приёмы ближнего боя"));
        // the pictures and the movements are the kit's own: the mod carries only the wish
        Assert.InRange(new FileInfo(t.Sub("Бой.eckmod")).Length, 300, 6000);
        var plan = ModInstaller.Plan(game, [one]);
        Assert.True(plan.CanInstall, string.Join("; ", plan.Problems));
        Assert.Equal(KitMoves.All.Count, plan.Abilities.Count);

        // two of them: one set, without what both do without; one with a kick of its author's own has his
        var two = Mod("Свой удар", p =>
        {
            var body = MotionImport.Body(game);
            var kick = AbilityTemplates.All.First(x => x.Key == "kick").Make();
            MotionEdits.Prepare(p, kick, "kick", body);
            AbilityEdits.Save(p, kick);
            p.MovesOff = ["guard", "roll"];
            // (one of the kit's he has changed goes as his own, its picture is still the kit's)
            var sweep = KitMoves.All.First(m => m.Key == "sweep").Ability.Clone();
            sweep.Cooldown = 5;
            AbilityEdits.Save(p, sweep);
        });
        Assert.Equal(ModManifest.MovesFormat, two.Manifest.Format);
        plan = ModInstaller.Plan(game, [one, two]);
        Assert.True(plan.CanInstall, string.Join("; ", plan.Problems));
        Assert.Equal(KitMoves.All.Count, plan.Abilities.Count);
        Assert.Contains(plan.Abilities, a => a.Number == 17 && a.IsMove);
        Assert.DoesNotContain(plan.Abilities, a => a.Number == KitMoves.All.First(m => m.Key == "kick").Ability.Number);
        Assert.Single(plan.Pictures);
        plan = ModInstaller.Plan(game, [two]);
        Assert.Equal(KitMoves.All.Count - 2, plan.Abilities.Count);
        // his player is told where they are learned, by a line of its own; by F5 it stands among the keys of the kit
        string Told(PlayOptions o, bool russian = true) => Encoding.GetEncoding(1251).GetString(PlayFile.Write(game, o with { Moves = true }, russian));
        var none = new PlayOptions(Bodies: false, Bars: false, Talk: false);
        Assert.Contains("\nsay moves Приёмы ближнего боя изучают в навыках: клавиша K\nen say moves Moves of close combat", Told(none));
        Assert.Contains("\nsay moves Moves of close combat", Told(none, russian: false));
        Assert.DoesNotContain("say hint", Told(none));
        Assert.Contains("K: навыки, приёмы", Told(new PlayOptions()));
        Assert.DoesNotContain("say moves", Told(new PlayOptions()));
        Assert.DoesNotContain("moves", Encoding.GetEncoding(1251).GetString(PlayFile.Write(game, none)));
        // nothing asked for — nothing there; a mod of numbers alone does not bring them either
        Assert.Throws<InvalidOperationException>(() => Mod("Пусто", _ => { }));
    }
}
