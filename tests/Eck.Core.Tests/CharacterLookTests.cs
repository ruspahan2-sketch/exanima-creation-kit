using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Export;
using Eck.Core.Levels;
using Eck.Core.Models;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>The game's skin colour, races and how a character record asks for its body to be painted.</summary>
public sealed class CharacterLookTests(ITestOutputHelper output)
{
    [Fact]
    public void Skin_colour_of_the_middle_is_a_grey_multiplier_about_0_46()
    {
        var c = SkinTone.Colour(0.5f, 0.5f);
        output.WriteLine($"середина: {c}");
        Assert.InRange(c.X, 0.44f, 0.48f);
        Assert.InRange(c.Y, 0.45f, 0.49f);
        Assert.InRange(c.Z, 0.45f, 0.49f);
        // the corners are the table's own colours: dark (shade 1) is darker than light (shade 0)
        var light = SkinTone.Colour(1, 0);
        var dark = SkinTone.Colour(0, 1);
        Assert.True(light.Length() > dark.Length() * 1.2f, $"{light} / {dark}");
    }

    [Fact]
    public void Hsv_and_srgb_helpers_match_the_usual_formulas()
    {
        Assert.Equal(new Vector3(0.5f), SkinTone.HsvToRgb(0.3f, 0, 0.5f));
        var red = SkinTone.HsvToRgb(0, 1, 1);
        Assert.Equal(new Vector3(1, 0, 0), red);
        Assert.Equal(0.5f, SkinTone.Encode(SkinTone.Linear(0.5f)), 3);
        Assert.Equal(0.2140f, SkinTone.Linear(0.5f), 3);
    }

    [Fact]
    public void Uv_offset_is_the_games_generator_minus_a_half()
    {
        var look = CharacterLook.Plain with { Seed = 12345 };
        uint s = unchecked(12345u * 0x8088405u + 1);
        Assert.Equal((float)(s * 2.3283064365386963E-10) - 0.5f, look.UvOffset.X, 5);
        Assert.InRange(look.UvOffset.Y, -0.5f, 0.5f);
    }

    [Fact]
    public void Mask_is_zero_without_decay_and_one_at_full()
    {
        Assert.Equal(0f, SkinPainter.Mask(1, 1, 0));
        Assert.Equal(1f, SkinPainter.Mask(1, 1, 1), 4);
        Assert.InRange(SkinPainter.Mask(0.5f, 0.5f, 1), 0.0f, 0.25f);
    }

    [Fact]
    public void Painting_without_decay_multiplies_the_diffuse_by_the_colour()
    {
        var img = new SkinImage(2, 2, Enumerable.Repeat((byte)200, 16).ToArray());
        var rgba = SkinPainter.Paint(new SkinSources(img, null, null, null, null, null), new Vector3(0.5f, 1f, 0.25f), 0, Vector2.Zero, 2, 2);
        Assert.Equal(100, rgba[0]);
        Assert.Equal(200, rgba[1]);
        Assert.Equal(50, rgba[2]);
        Assert.Equal(255, rgba[3]);
    }

    [SkippableFact]
    public void Races_name_their_bodies_and_only_humans_rot()
    {
        using var game = GameData.Open(RealGame.Require());
        var races = RaceTable.Load(game);
        Assert.Equal(18, races.Count);
        var human = races[1];
        Assert.Equal("Human", human.Name);
        Assert.True(human.CanDecompose && human.HasSexes);
        Assert.Equal("Skel", races[2].Body);
        Assert.Equal("skelbase.rfc", races[2].BodyPath.Name);
        Assert.All(races.Values.Where(r => r.Id != 1), r => Assert.False(r.CanDecompose, r.Name));
        // every race's body is in the game
        Assert.All(races.Values, r => Assert.NotNull(game.FindEntry(r.BodyPath)));
    }

    [SkippableFact]
    public void Zombies_of_the_first_level_rot_and_their_skin_is_painted()
    {
        using var game = GameData.Open(RealGame.Require());
        var races = RaceTable.Load(game);
        var doc = new LevelDocument(StoryStart.Level, game.Read(StoryStart.Level));
        var zombie = doc.Creatures.First(c => c.Template == 1);
        var look = CharacterLook.Read(doc.CharacterOf(zombie)!)!;
        output.WriteLine($"Zombie01: {look}, Decomp {look.DecompFor(races[look.RaceId])}, SknCol {look.SkinColour}, UVOfs {look.UvOffset}");
        Assert.Equal(1, look.RaceId);
        Assert.Equal(0x8000, look.Tone);
        Assert.Equal(1f, look.DecompFor(races[1]));
        int rotting = 0, all = 0;
        foreach (var c in doc.Creatures)
        {
            if (doc.CharacterOf(c) is not { } r || CharacterLook.Read(r) is not { } l)
                continue;
            all++;
            if (l.DecompFor(races.GetValueOrDefault(l.RaceId)) > 0)
                rotting++;
        }
        output.WriteLine($"существ с записью {all}, гниющих {rotting}");
        Assert.True(rotting > 0 && rotting <= all);

        var src = SkinSources.Load(game, look.FemaleFor(races[1]), 256);
        var rot = SkinPainter.Paint(src, look.SkinColour, 1, look.UvOffset, 256, 256);
        var fresh = SkinPainter.Paint(src, look.SkinColour, 0, look.UvOffset, 256, 256);
        double Mean(byte[] p, int ch) => Enumerable.Range(0, p.Length / 4).Average(i => (double)p[i * 4 + ch]);
        output.WriteLine($"свежая кожа {Mean(fresh, 0):F0}/{Mean(fresh, 1):F0}/{Mean(fresh, 2):F0}, гнилая {Mean(rot, 0):F0}/{Mean(rot, 1):F0}/{Mean(rot, 2):F0}");
        Assert.NotEqual(Mean(fresh, 1), Mean(rot, 1));
        if (Environment.GetEnvironmentVariable("ECK_SKIN_DUMP") is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "skin_fresh.png"), TextureExport.EncodePng(Flip(fresh, 256, 256), 256, 256));
            File.WriteAllBytes(Path.Combine(dir, "skin_rot.png"), TextureExport.EncodePng(Flip(rot, 256, 256), 256, 256));
        }
    }

    private static byte[] Flip(byte[] rgba, int w, int h)
    {
        var o = new byte[rgba.Length];
        for (int y = 0; y < h; y++)
            Array.Copy(rgba, y * w * 4, o, (h - 1 - y) * w * 4, w * 4);
        return o;
    }
}

/// <summary>humanoid.rsq, posing the base body and binding the skin to it.</summary>
public sealed class BodyPoseTests(ITestOutputHelper output)
{
    /// <summary>
    /// Lying bodies of the game's levels: the bones of a record (EB00 by number, E100 in the race body's node order)
    /// hold together — each joint sits where its parent's posed frame puts it (within a few cm).
    /// </summary>
    [SkippableFact]
    public void Lying_bodies_of_the_levels_hold_together()
    {
        using var game = GameData.Open(RealGame.Require());
        var races = RaceTable.Load(game);
        int bodies = 0, eb = 0, e1 = 0;
        float worst = 0;
        foreach (var name in new[] { "exanima01.rfc", "exanima02.rfc", "exanima05_sw.rfc", "exanima07_sw.rfc" })
        {
            var level = game.ReadModel(new AssetPath("Resource.rpk", name));
            var cb = LevelCreatures.BaseChunk(level) is { } chunk ? CreatureBase.Parse(chunk) : null;
            foreach (var c in LevelCreatures.Records(level).Where(c => c.HasPose))
            {
                var look = c.FromLevelBase && cb?.Record(c.Template) is { } r ? CharacterLook.Read(r) : null;
                var race = look != null ? races.GetValueOrDefault(look.RaceId) : null;
                var body = race != null && game.FindEntry(race.BodyPath) != null ? race.BodyPath : new AssetPath("Resource.rpk", "humanbase.rfc");
                var skeleton = BodySkeleton.From(game.ReadModel(body));
                var bones = c.PoseBones(skeleton.Order);
                Assert.NotNull(bones);
                Assert.True(skeleton.Rest.Keys.All(bones!.ContainsKey), $"{name}: не все кости ({bones.Count})");
                float gap = 0;
                foreach (var (bone, parent) in skeleton.Parent.Where(kv => kv.Value > 0))
                {
                    Matrix4x4.Invert(skeleton.Rest[parent], out var inv);
                    var expected = Vector3.Transform(skeleton.Rest[bone].Translation, inv * bones[parent]);
                    gap = Math.Max(gap, Vector3.Distance(expected, bones[bone].Translation));
                }
                worst = Math.Max(worst, gap);
                bodies++;
                if (c.Body.AsSpan().IndexOf(BitConverter.GetBytes(RfcCreature.BonesEB00)) >= 0) eb++; else e1++;
                output.WriteLine($"{name}: шаблон {c.Template} ({race?.Name ?? "?"}, {body.Entry}), сустав расходится до {gap:F1} см, " +
                                 $"таз ({bones[1].Translation.X:F0}, {bones[1].Translation.Y:F0}, {bones[1].Translation.Z:F0}), запись {c.Position.Y:F0}");
            }
        }
        output.WriteLine($"лежащих тел {bodies} (EB00 {eb}, E100 {e1}), худший сустав {worst:F1} см");
        Assert.True(bodies > 0);
        // the bodies were left by the game's physics: its joints give a little (0.3–6.7 cm in these levels)
        Assert.InRange(worst, 0, 8f);
    }

    [SkippableFact]
    public void Motions_read_to_the_end_and_idle_puts_the_hands_at_the_hips()
    {
        using var game = GameData.Open(RealGame.Require());
        var motions = HumanoidMotions.Load(game)!;
        Assert.Equal(18, motions.Bones);
        Assert.Equal(48, motions.SlotNames.Count);
        Assert.Equal(32, motions.Sets.Count);
        Assert.Equal("Idle", motions.SlotNames[19]);
        var idle = motions.Idle()!;
        var skeleton = BodySkeleton.From(game.ReadModel(new AssetPath("Resource.rpk", "humanbase.rfc")));
        Assert.Equal(18, skeleton.Rest.Count);
        Assert.Equal(13, skeleton.Parent[17]);
        Assert.Equal(9, skeleton.Parent[11]);
        var pose = skeleton.Pose(idle);
        var pelvis = pose[1].Translation;
        var rHand = pose[17].Translation - pelvis;
        var lHand = pose[18].Translation - pelvis;
        output.WriteLine($"таз {pelvis}, правая кисть {rHand}, левая {lHand}");
        // the research's numbers (work/research/rsq/REPORT.md §6): (−28.3, −6.2, 9.3) and (29.3, −5.8, 2.3)
        Assert.InRange(Vector3.Distance(rHand, new Vector3(-28.3f, -6.2f, 9.3f)), 0, 0.6f);
        Assert.InRange(Vector3.Distance(lHand, new Vector3(29.3f, -5.8f, 2.3f)), 0, 0.6f);
        // the soles stand on the floor
        var skin = SkinBinding.SkinMatrices(skeleton.Rest, pose);
        float lowest = skeleton.Points.SelectMany(kv => kv.Value.Select(p => Vector3.Transform(p, skin[kv.Key]).Y)).Min();
        output.WriteLine($"ниже всего: {lowest:F2}");
        Assert.InRange(lowest, -2f, 2f);
    }

    [SkippableFact]
    public void The_skin_binds_to_the_nearest_parts_and_follows_the_pose()
    {
        using var game = GameData.Open(RealGame.Require());
        var skeleton = BodySkeleton.From(game.ReadModel(new AssetPath("Resource.rpk", "humanbase.rfc")));
        var morph = ModelBuilder.Build(game.ReadModel(new AssetPath("Resource.rpk", "humanmorph.rfc")));
        var part = morph.Parts.Single(p => p.Surfaces.Count > 0);
        var points = part.Surfaces.SelectMany(s => s.Positions).Select(p => Vector3.Transform(p, part.World)).ToList();
        var indices = new List<uint>();
        int baseIndex = 0;
        foreach (var s in part.Surfaces)
        {
            indices.AddRange(s.Indices.Select(i => (uint)(i + baseIndex)));
            baseIndex += s.Positions.Length;
        }
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var binding = SkinBinding.Compute(points, indices, skeleton.Points.Select(kv => (kv.Key, kv.Value)).ToList());
        output.WriteLine($"вершин {points.Count}, привязка за {watch.ElapsedMilliseconds} мс");
        Assert.Equal(points.Count, binding.Count);
        // the top of the head follows the head, the lowest point a foot
        int top = points.IndexOf(points.MaxBy(p => p.Y));
        int bottom = points.IndexOf(points.MinBy(p => p.Y));
        Assert.Equal(10, binding.Bones[top * SkinBinding.PerVertex]);
        Assert.Contains(binding.Bones[bottom * SkinBinding.PerVertex], new[] { 4, 7 });
        var pose = skeleton.Pose(HumanoidMotions.Load(game)!.Idle()!);
        var skin = SkinBinding.SkinMatrices(skeleton.Rest, pose);
        var posed = points.Select((p, i) => Vector3.Transform(p, binding.MatrixOf(i, skin))).ToList();
        float width = posed.Max(p => p.X) - posed.Min(p => p.X), restWidth = points.Max(p => p.X) - points.Min(p => p.X);
        output.WriteLine($"ширина в А-позе {restWidth:F0} см, в стойке {width:F0} см; высота {posed.Max(p => p.Y):F0}");
        Assert.True(width < restWidth * 0.6f, "руки не опустились");
        Assert.InRange(posed.Min(p => p.Y), -3f, 3f);
    }
}
