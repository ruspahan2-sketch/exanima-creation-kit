using System.Numerics;
using System.Text;
using Eck.Core.Abilities;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Mods;
using Eck.Core.Motions;
using Eck.Core.Projects;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Movements of the project's own (the user's point 25): fitted to the game's body, looked over, what the module and a player of the mod get of them.</summary>
public class MotionTests(ITestOutputHelper output)
{
    /// <summary>The bones of the game's human as programs call them, by their numbers.</summary>
    private static readonly string[][] Names =
    [
        // Mixamo, Rigify, Unreal, 3ds Max, the game itself
        ["mixamorig:Hips", "mixamorig:RightUpLeg", "mixamorig:RightLeg", "mixamorig:RightFoot", "mixamorig:LeftUpLeg", "mixamorig:LeftLeg", "mixamorig:LeftFoot", "mixamorig:Spine", "mixamorig:Spine2", "mixamorig:Head",
            "mixamorig:RightShoulder", "mixamorig:RightArm", "mixamorig:RightForeArm", "mixamorig:LeftShoulder", "mixamorig:LeftArm", "mixamorig:LeftForeArm", "mixamorig:RightHand", "mixamorig:LeftHand"],
        ["DEF-spine", "DEF-thigh.R", "DEF-shin.R", "DEF-foot.R", "DEF-thigh.L", "DEF-shin.L", "DEF-foot.L", "DEF-spine.001", "DEF-spine.003", "head", "DEF-shoulder.R", "DEF-upper_arm.R", "DEF-forearm.R", "DEF-shoulder.L",
            "DEF-upper_arm.L", "DEF-forearm.L", "DEF-hand.R", "DEF-hand.L"],
        ["pelvis", "thigh_r", "calf_r", "foot_r", "thigh_l", "calf_l", "foot_l", "spine_01", "spine_03", "head", "clavicle_r", "upperarm_r", "lowerarm_r", "clavicle_l", "upperarm_l", "lowerarm_l", "hand_r", "hand_l"],
        ["Bip01 Pelvis", "Bip01 R Thigh", "Bip01 R Calf", "Bip01 R Foot", "Bip01 L Thigh", "Bip01 L Calf", "Bip01 L Foot", "Bip01 Spine", "Bip01 Spine2", "Bip01 Head", "Bip01 R Clavicle", "Bip01 R UpperArm", "Bip01 R Forearm",
            "Bip01 L Clavicle", "Bip01 L UpperArm", "Bip01 L Forearm", "Bip01 R Hand", "Bip01 L Hand"],
        ["01Pelvis", "02RULeg", "03RLLeg", "04RFoot", "05LULeg", "06LLLeg", "07LFoot", "08Belly", "09Chest", "10Head", "11RShld", "12RUArm", "13RFArm", "14LShld", "15LUArm", "16LFarm", "17RHand", "18LHand"],
    ];

    /// <summary>
    /// A movement of the game on a skeleton that calls the bones otherwise, is of another size, looks aside at rest and holds the arms straight out there: as a file of another
    /// program would have it.
    /// </summary>
    private static SourceMotion Foreign(MotionBody body, Motion motion, string[] names, float size, float aside, bool armsOut)
    {
        var skeleton = body.Skeleton;
        var place = Matrix4x4.CreateScale(size) * Matrix4x4.CreateRotationY(aside);
        // the arms at rest point to the sides: each bone with its own axes is turned there, joint after joint (the hand as the forearm)
        var rest = skeleton.Rest.ToDictionary(r => r.Key, r => r.Value);
        if (armsOut)
            foreach (var (chain, side) in new[] { (new[] { MotionBody.RightArm, MotionBody.RightForearm, MotionBody.RightHand }, -1f), (new[] { MotionBody.LeftArm, MotionBody.LeftForearm, MotionBody.LeftHand }, 1f) })
            {
                var at = body.Place(chain[0]);
                for (int i = 0; i < chain.Length; i++)
                {
                    int k = Math.Min(i, chain.Length - 2);
                    var along = body.Place(chain[k + 1]) - body.Place(chain[k]);
                    rest[chain[i]] = Turn(skeleton.Rest[chain[i]]) * Matrix4x4.CreateFromQuaternion(MotionFit.Arc(along, new Vector3(side, 0, 0))) with { M41 = at.X, M42 = at.Y, M43 = at.Z };
                    at += new Vector3(side, 0, 0) * along.Length();
                }
            }
        // the bones the other way round than the game keeps them: fingers and a helper between, which nobody asked for
        var order = Enumerable.Range(1, 18).Reverse().ToList();
        var bones = order.Select(b => names[b - 1]).Append("LeftHandIndex1").ToList();
        var parents = order.Select(b => skeleton.Parent[b] is > 0 and var p ? order.IndexOf(p) : -1).Append(order.IndexOf(MotionBody.LeftHand)).ToList();
        Matrix4x4[] All(IReadOnlyDictionary<int, Matrix4x4> m) => order.Select(b => m[b] * place).Append(m[MotionBody.LeftHand] * place).ToArray();
        // (how the bones rest does not change how they stand in the movement: the axes are the bones' own)
        var frames = motion.Keys.Select(k => All(BodyPose.Pose(skeleton.Rest, skeleton.Parent, k))).ToList();
        return new SourceMotion { Fps = 30, Action = "test", Bones = bones, Parents = parents, Rest = All(rest), Frames = frames };

        static Matrix4x4 Turn(Matrix4x4 m) => Matrix4x4.CreateFromQuaternion(MotionBody.TurnOf(m));
    }

    [SkippableFact]
    public void A_movement_comes_back_whatever_the_bones_are_called_and_however_they_rest()
    {
        using var game = GameData.Open(RealGame.Require());
        var body = MotionImport.Body(game);
        var motions = HumanoidMotions.Load(game)!;
        var kick = motions.Find(HumanoidMotions.BaseSet, "Kick")!;
        for (int i = 0; i < Names.Length; i++)
        {
            foreach (bool armsOut in new[] { false, true })
            {
                var clip = MotionFit.Fit(Foreign(body, kick, Names[i], i % 2 == 0 ? 0.01f : 1.3f, i * 0.9f, armsOut), body);
                Assert.Equal(kick.Keys.Count, clip.Frames.Count);
                float worst = 0;
                for (int k = 0; k < clip.Frames.Count; k++)
                {
                    var real = BodyPose.Pose(body.Skeleton.Rest, body.Skeleton.Parent, kick.Keys[k]);
                    var at = body.Places(clip.Frames[k]);
                    worst = Enumerable.Range(1, 18).Max(b => Math.Max(worst, Vector3.Distance(real[b].Translation - real[1].Translation, at[b - 1] - at[0])));
                }
                output.WriteLine($"{Names[i][0]}, arms out {armsOut}: {worst:0.00} cm");
                Assert.InRange(worst, 0, 0.6f);
            }
        }
    }

    [Fact]
    public void What_is_no_man_is_refused_by_the_names_of_what_it_lacks()
    {
        var dog = new SourceMotion { Bones = ["root", "head", "tail", "pawfl"], Parents = [-1, 0, 0, 0], Rest = new Matrix4x4[4], Frames = [new Matrix4x4[4], new Matrix4x4[4]] };
        var ex = Assert.Throws<InvalidDataException>(() => dog.Match());
        Assert.Contains("правое бедро", ex.Message);
        Assert.Contains("и ещё", ex.Message);
    }

    [SkippableFact]
    public void The_movements_of_the_kit_are_known_by_themselves_and_keep_their_frames()
    {
        WholeKit.Require();
        using var game = GameData.Open(RealGame.Require());
        var body = MotionImport.Body(game);
        var kick = MotionEdits.OfKit("kick", body);
        output.WriteLine(MotionFacts.Say(kick.Motion, kick.Clip));
        Assert.False(kick.Motion.Lies);
        Assert.Equal(MotionBody.RightFoot, kick.Motion.Strike);
        var cut = MotionCut.Of(kick.Clip, kick.Motion, body);
        // he looks ahead as he begins, the foot goes by before him about a metre off at the height of a head
        Assert.InRange(MathF.Abs(MotionFacts.Looks(cut.Frames[0], body, false)), 0, 0.01f);
        Assert.InRange(cut.Reach, 90, 135);
        Assert.InRange(cut.High, 110, 165);
        Assert.InRange(cut.Moment, cut.From, cut.To);
        var rise = MotionEdits.OfKit("kipup", body);
        output.WriteLine(MotionFacts.Say(rise.Motion, rise.Clip));
        Assert.True(rise.Motion is { Lies: true, Strike: 0 });
        // it is let go when he stands again, not in the squat he lands in
        Assert.InRange(rise.Clip.Frames[rise.Motion.Last - 1].Root.Y, body.Hip * 0.55f, body.Hip);

        var data = kick.Clip.Write();
        var read = MotionClip.Read(data);
        Assert.Equal(data, read.Write());
        Assert.Throws<InvalidDataException>(() => MotionClip.Read(data.AsSpan(0, data.Length - 4)));
        BitConverter.TryWriteBytes(data.AsSpan(16 + 12), float.NaN);
        Assert.Contains("поворот кости 1", Assert.Throws<InvalidDataException>(() => MotionClip.Read(data)).Message);
        // the mannequin is drawn: something light on the dark, the way of the leg behind it
        var picture = new byte[200 * 160 * 4];
        MotionPicture.Draw(picture, 200, 160, kick.Clip, body, kick.Motion.StrikeFrom + 5, kick.Motion, new MotionCamera(0.7f, 0.3f, new Vector3(0, 85, 0), 0.65f));
        Assert.InRange(Enumerable.Range(0, 200 * 160).Count(i => picture[i * 4] > 110), 400, 12000);
        Assert.InRange(MotionPicture.IconPng(cut, body).Length, 5000, 400000);
    }

    [SkippableFact]
    public void Techniques_go_into_the_game_with_their_movements_and_into_a_mod()
    {
        WholeKit.Require();
        var install = RealGame.Require();
        using var game = GameData.Open(install);
        var body = MotionImport.Body(game);
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("Project"), "Приёмы", install);
        OwnAbility Ability(EckProject p, string key, int number)
        {
            var template = AbilityTemplates.All.First(x => x.Key == key);
            var a = template.Make();
            a.Number = number;
            MotionEdits.Prepare(p, a, template.Motion!, body);
            AbilityEdits.Save(p, a);
            return a;
        }
        var kick = Ability(project, "kick", 17);
        Ability(project, "kipup", 18);
        Assert.Equal(2, MotionEdits.Load(project).Count);
        Assert.Equal(["«Удар ногой с разворота»"], MotionEdits.Users(project, 0x4B49434B));
        Assert.NotNull(AbilityEdits.Picture(project, kick));

        // the module: Alt and the left button is «by 1», knocked down — «by 3»; known at once in the author's own test, learned by a player
        var problems = new List<string>();
        var ready = AbilityEdits.Ready(AbilityEdits.Load(project), problems);
        var files = MotionEdits.With(AbilityEdits.Files(ready, test: true), game, project, problems)!;
        Assert.Empty(problems);
        var lines = Encoding.Latin1.GetString(files[AbilityEdits.ModuleFile]).Split('\n');
        // (not with a weapon for both hands, the user's point 63: an ability made before 0.9.72 says nothing of it and is so too)
        Assert.EndsWith("grant 1 creatures 6000 by 1 onehand 1 move 1", lines[1]);
        Assert.Null(kick.TwoHanded);
        Assert.False(kick.WithTwoHanded);
        Assert.Contains(lines, l => l.StartsWith($"step {MotionEdits.Op} who 0 next -1 other 1 a {0x434B} b {0x4B49} c 100 d 0 "));
        // (only from the back, which an ability made before 0.9.68 is too)
        Assert.Contains(lines, l => l.EndsWith("grant 1 creatures 3000 by 3 back 1 move 2"));
        Assert.Contains("grant 0 creatures 6000 by 1", Encoding.Latin1.GetString(AbilityEdits.Compile(ready)));
        // what the other abilities have is as it was: no «by» at all
        var dash = AbilityTemplates.All.First(x => x.Key == "dash").Make();
        Assert.EndsWith("creatures 7000", Encoding.Latin1.GetString(AbilityEdits.Compile([dash])).Split('\n')[1]);
        dash.TwoHanded = false;
        Assert.EndsWith("creatures 7000 onehand 1", Encoding.Latin1.GetString(AbilityEdits.Compile([dash])).Split('\n')[1]);
        var free = kick.Clone();
        free.TwoHanded = true;
        Assert.EndsWith("creatures 6000 by 1 move 1", Encoding.Latin1.GetString(AbilityEdits.Compile([free])).Split('\n')[1]);

        // eck_motions.c, «Load»: the magic, how many, and for each eight numbers, eight more for every blow, and its frames
        var bin = files[MotionEdits.ModuleFile];
        Assert.Equal((0x324F4D45, 2), (BitConverter.ToInt32(bin, 0), BitConverter.ToInt32(bin, 4)));
        int at = 8;
        foreach (var l in MotionEdits.Load(project))
        {
            var cut = MotionCut.Of(l.Clip, l.Motion, body);
            int I(int k) => BitConverter.ToInt32(bin, at + k * 4);
            float F(int k) => BitConverter.ToSingle(bin, at + k * 4);
            Assert.Equal((l.Motion.Id, l.Motion.Last - l.Motion.First + 1, 18, l.Motion.Lies ? 1 : 0, l.Motion.Strike > 0 ? 1 : 0), ((uint)I(0), I(1), I(2), I(3), I(4)));
            Assert.Equal((60f, body.Leg, cut.Turn), (F(5), F(6), F(7)));
            if (l.Motion.Strike > 0)
                Assert.Equal((l.Motion.Strike, cut.From, cut.To, 0, cut.Moment, cut.Reach, cut.High, 1f), (I(8), I(9), I(10), I(11), F(12), F(13), F(14), F(15)));
            at += (8 + 8 * I(4)) * 4 + I(1) * 300;
        }
        Assert.Equal(bin.Length, at);

        // a mod carries the frames, not where the author keeps the file; an older installer refuses it (the kit's own moves of close combat are KitMoveTests' matter)
        project.ModMoves = false;
        var mine = MotionEdits.Load(project).First(l => l.Motion.Id == 0x4B49434B);
        mine.Motion.Source = @"C:\Users\somebody\kick.fbx";
        MotionEdits.Save(project, mine);
        var one = ModPackage.Open(ModBuilder.Build(game, project.Id, new ModInfo("Приёмы"), ModBuilder.Collect(game, project), t.Sub("one.eckmod")).File);
        Assert.Equal((ModManifest.MotionsFormat, 2), (one.Manifest.Format, one.Manifest.Motions!.Count));
        Assert.Contains(one.Manifest.Motions, m => m.Source == "kick.fbx");
        Assert.Contains(one.Lines, l => l.StartsWith("Свои движения (2)"));

        // another author has taken the same kick and cut it otherwise: both go in, his blocks play his
        var second = EckProject.Create(t.Sub("Second"), "Другой", install);
        second.ModMoves = false;
        Ability(second, "kick", 17);
        var his = MotionEdits.Load(second).Single();
        his.Motion.First += 9;
        MotionEdits.Save(second, his);
        var other = ModPackage.Open(ModBuilder.Build(game, second.Id, new ModInfo("Другой"), ModBuilder.Collect(game, second), t.Sub("two.eckmod")).File);
        var plan = ModInstaller.Plan(game, [one, other]);
        Assert.True(plan.CanInstall, string.Join("; ", plan.Problems));
        Assert.Equal(3, plan.Motions.Count);
        var renumbered = plan.Motions[^1].Motion;
        Assert.NotEqual(0x4B49434Bu, renumbered.Id);
        Assert.Equal(his.Motion.First, renumbered.First);
        var follows = plan.Abilities.Single(a => a.Number != 17 && a.Number != 18);
        Assert.Equal(renumbered.Id, LevelRef.Of(follows.Nodes.First(n => n.Kind == MotionEdits.Block).Text(MotionEdits.Param)).Id);
        // the same one twice is one
        Assert.Equal(2, ModInstaller.Plan(game, [one]).Motions.Count);
    }

    [SkippableFact]
    public void A_movement_of_the_project_is_renamed_and_removed_and_its_blocks_know()
    {
        WholeKit.Require();
        using var game = GameData.Open(RealGame.Require());
        var body = MotionImport.Body(game);
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("Project"), "Движения", null);
        // (a movement of the kit's own is always there: this one is the author's)
        var made = MotionEdits.OfKit("kick", body);
        made.Motion.Id = 0x80000001;
        MotionEdits.Save(project, made);
        var a = AbilityTemplates.Technique(made.Motion.Id, made.Motion.Name, lies: false, strikes: true);
        AbilityEdits.Save(project, a);
        made.Motion.Name = "Вертушка";
        MotionEdits.Save(project, made);
        Assert.Equal(1, MotionEdits.Named(project, made.Motion));
        Assert.Equal(0, MotionEdits.Named(project, made.Motion));
        Assert.Contains("«Вертушка»", AbilityBlocks.Say(AbilityEdits.Load(project).Single().Nodes[0]));
        // the numbers an author puts in are looked at
        made.Motion.Last = 500;
        Assert.Contains("от 1 до 123", MotionEdits.Problem(made));
        made.Motion.Last = 60;
        Assert.Contains("кадры удара", MotionEdits.Problem(made));
        Assert.True(MotionEdits.Remove(project, made.Motion));
        Assert.False(MotionEdits.Any(project));
        Assert.Equal(["движения «Вертушка» в проекте нет"], MotionEdits.Missing(AbilityEdits.Load(project), new HashSet<uint>()));
        // a block that plays nothing yet cannot go into the game; one a movement touches has a target without «Найти цель»
        a.Nodes[0].SetText(MotionEdits.Param, "");
        Assert.Contains(AbilityEdits.Problems(a), p => p.Fatal && p.Text.Contains("не выбрано движение"));
        a.Nodes[0].SetText(MotionEdits.Param, "4B49434B Удар");
        Assert.Empty(AbilityEdits.Problems(a));
        a.Nodes[0].Other = 0;
        Assert.NotEmpty(AbilityEdits.Problems(a));
    }
}
