using System.Buffers.Binary;
using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rpk;
using Eck.Core.Mods;
using Eck.Core.Models;
using Eck.Core.Physics;
using Eck.Core.Projects;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Physics bodies of models (0x3DD0B001), physical material codes and the project's physics changes.</summary>
public sealed class PhysicsTests(ITestOutputHelper output)
{
    /// <summary>A body as the game stores one: a tetrahedron of particles, two spheres, one pin and one slide.</summary>
    private static byte[] SampleBody(float inverseMass = 0.5f, float[]? factors = null, bool rope = false)
    {
        factors ??= [16, 16, 16, 16];
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(0x10000400u);
        w.Write(inverseMass);
        Vector3[] tetra = [new(10, 0, -6), new(-10, 0, -6), new(0, 10, 6), new(0, -10, 6)];
        foreach (var p in tetra)
        {
            w.Write(p.X);
            w.Write(p.Y);
            w.Write(p.Z);
        }
        foreach (var f in factors)
            w.Write(f);
        w.Write(0.75f);
        w.Write(1f);
        w.Write(0u);
        w.Write(3u);
        w.Write(0u);
        // spheres
        w.Write(0xCD00u);
        w.Write(8 + 2 * 16);
        w.Write(0u);
        w.Write(2u);
        foreach (var (c, r) in new[] { (new Vector3(-3, 0, 0), 4f), (new Vector3(3, 0, 0), 4f) })
        {
            w.Write(c.X);
            w.Write(c.Y);
            w.Write(c.Z);
            w.Write(r);
        }
        // links: a pin and a slide (flag 4 adds the axis)
        w.Write(0xDDB0u);
        w.Write(4 + 40 + 52 + (rope ? 40 : 0));
        w.Write(rope ? 3u : 2u);
        void Link(uint flags, Vector3 a, Vector3 b, float max, Vector3? axis)
        {
            w.Write(flags);
            foreach (var v in new[] { a, b })
            {
                w.Write(v.X);
                w.Write(v.Y);
                w.Write(v.Z);
            }
            w.Write(max);
            w.Write(1f);
            w.Write(0.2f);
            if (axis is { } x)
            {
                w.Write(x.X);
                w.Write(x.Y);
                w.Write(x.Z);
            }
        }
        Link(0, new Vector3(0, 5, 0), new Vector3(0, 5, 0), 0, null);
        Link(4, new Vector3(0, -5, 0), new Vector3(1, -5, 0), 12, Vector3.UnitY);
        if (rope) // a door's stop: the corner within 8 cm of a point 5 cm away
            Link(0, new Vector3(10, 0, 0), new Vector3(10, 0, 5), 8, null);
        return ms.ToArray();
    }

    [Fact]
    public void Body_reads_its_parts_and_writes_back_only_the_header()
    {
        var data = SampleBody(0.25f, [8, 16, 16, 32]);
        var body = PhysicsBody.Parse(data);
        Assert.Equal(data, body.ToBytes());
        Assert.Equal(4f, body.Mass, 3);
        Assert.Equal(2, body.Spheres.Count);
        Assert.Equal(2, body.Links.Count);
        Assert.True(body.Links[0].IsPin);
        Assert.True(body.Links[1].Slides);
        Assert.Equal(Vector3.UnitY, body.Links[1].Axis);
        Assert.Equal(12f, body.Links[1].MaxDistance);
        Assert.Equal([PhysicsBody.SpheresTag, PhysicsBody.LinksTag], body.SectionTags);
        // shares follow 1/factor: 1/8 : 1/16 : 1/16 : 1/32
        Assert.Equal(4f / 9, body.Share(0), 4);
        Assert.Equal(1f / 9, body.Share(3), 4);
        var expected = (body.Particles[0] * 4 + body.Particles[1] * 2 + body.Particles[2] * 2 + body.Particles[3]) / 9;
        Assert.True(Vector3.Distance(expected, body.CentreOfMass) < 1e-4f);
        var (min, max) = body.SphereBounds!.Value;
        Assert.Equal(new Vector3(-7, -4, -4), min);
        Assert.Equal(new Vector3(7, 4, 4), max);

        // mass: only bytes 4..7 change
        body.SetMass(10);
        var changed = body.ToBytes();
        Assert.Equal(0.1f, BinaryPrimitives.ReadSingleLittleEndian(changed.AsSpan(4)), 5);
        Assert.Equal(data.AsSpan(8).ToArray(), changed.AsSpan(8).ToArray());
        // a copy of a changed body keeps the change and still knows the game's values
        var copy = body.Clone();
        Assert.Equal(0.1f, copy.InverseMass, 5);
        Assert.Equal(0.25f, copy.OriginalInverseMass);
        Assert.Equal(data, copy.Original.ToArray());
        Assert.Throws<ArgumentOutOfRangeException>(() => body.SetMass(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => body.SetMass(float.NaN));

        // centre of mass: inside the tetrahedron moves (shares as asked, Σ 4/factor = 1); outside is refused
        var target = body.ParticleMiddle + new Vector3(1, 1, 0);
        Assert.True(body.SetCentreOfMass(target));
        Assert.True(Vector3.Distance(target, body.CentreOfMass) < 1e-3f);
        Assert.Equal(1f, body.Factors.Sum(f => 4 / f), 4);
        Assert.False(body.SetCentreOfMass(new Vector3(100, 0, 0)));
        body.ResetCentreOfMass();
        Assert.Equal([8f, 16f, 16f, 32f], body.Factors);
        Assert.Throws<Eck.Core.IO.EckFormatException>(() => PhysicsBody.Parse(data.AsSpan(0, data.Length - 3).ToArray()));
    }

    [Fact]
    public void Links_change_only_their_three_numbers_and_a_rope_never_gets_shorter_than_it_stands()
    {
        var data = SampleBody(rope: true);
        var body = PhysicsBody.Parse(data);
        Assert.Equal(data, body.ToBytes());
        Assert.Equal(3, body.Links.Count);
        Assert.Equal(["шарнир", "скольжение по оси", "трос"], body.Links.Select(l => l.KindText));
        Assert.True(body.Links[2].IsRope);
        Assert.Equal(5f, body.RestDistance(body.Links[2]), 4);
        Assert.Equal(5f, body.MinRope(2), 4);

        // a pin and a slide have no length to change; a rope not below its standing distance, not NaN
        Assert.Throws<ArgumentException>(() => body.SetLink(0, length: 3));
        Assert.Throws<ArgumentException>(() => body.SetLink(1, length: 20));
        Assert.Throws<ArgumentException>(() => body.SetLink(2, length: 4.5f));
        Assert.Throws<ArgumentException>(() => body.SetLink(2, length: float.NaN));
        Assert.Throws<ArgumentException>(() => body.SetLink(2, strength: -1));
        Assert.Throws<ArgumentException>(() => body.SetLink(2, softness: 1.5f));
        Assert.Throws<ArgumentOutOfRangeException>(() => body.SetLink(3, strength: 1));
        Assert.Equal(data, body.ToBytes());

        body.SetLink(2, length: 14);
        body.SetLink(0, strength: 0.5f, softness: 0.4f);
        var changed = body.ToBytes();
        int rope = body.LinkOffset(2), pin = body.LinkOffset(0);
        var differing = Enumerable.Range(0, data.Length).Where(i => data[i] != changed[i]).ToList();
        Assert.All(differing, i => Assert.True(i - rope is >= 28 and < 32 || i - pin is >= 32 and < 40, $"байт {i}"));
        Assert.Equal(14f, BinaryPrimitives.ReadSingleLittleEndian(changed.AsSpan(rope + 28)));
        Assert.Equal(0.5f, BinaryPrimitives.ReadSingleLittleEndian(changed.AsSpan(pin + 32)));
        var again = PhysicsBody.Parse(changed);
        Assert.Equal(14f, again.Links[2].MaxDistance);
        Assert.Equal(0.4f, again.Links[0].Softness);
        Assert.Equal(12f, again.Links[1].MaxDistance);

        // a copy keeps the change; the game's values stay known; back to the game's — the same bytes
        var copy = body.Clone();
        Assert.Equal(14f, copy.Links[2].MaxDistance);
        Assert.Equal(8f, copy.OriginalLink(2).MaxDistance);
        copy.ResetLinks(2);
        Assert.Equal(8f, copy.Links[2].MaxDistance);
        Assert.Equal(0.5f, copy.Links[0].Strength);
        copy.ResetLinks();
        Assert.Equal(data, copy.ToBytes());
    }

    [Fact]
    public void Material_codes_read_and_write_as_four_bytes()
    {
        Assert.Equal("камень (stn)", PhysicsMaterials.Of("Stn").Title);
        Assert.Equal("glss", PhysicsMaterials.Of("GlsS").Code);
        Assert.Equal("неизвестный", PhysicsMaterials.Of("zzz").Russian);
        Assert.Equal("нет", PhysicsMaterials.Of("").Russian);
        Assert.Equal(new byte[] { (byte)'w', (byte)'o', (byte)'d', 0 }, PhysicsMaterials.Bytes("wod"));
        Assert.Equal(new byte[4], PhysicsMaterials.Bytes(""));
        Assert.Throws<ArgumentException>(() => PhysicsMaterials.Bytes("metal"));
        Assert.Throws<ArgumentException>(() => PhysicsMaterials.Bytes("m1"));
        Assert.Equal("stncol", PhysicsMaterials.SoundStem("Stn"));
    }

    [SkippableFact]
    public void Game_bodies_read_back_byte_for_byte_and_sit_in_their_spheres()
    {
        var install = RealGame.Require();
        using var archive = RpkArchive.Open(Path.Combine(install.Directory, "Objects.rpk"));
        int models = 0, bodies = 0, slots = 0, links = 0, ropes = 0;
        var masses = new List<float>();
        foreach (var e in archive.Entries.Take(400))
        {
            if (e.Size < 64 || !RfcReader.LooksLikeRfc(archive.ReadHead(e, 16)))
                continue;
            var file = archive.Read(e);
            var rfc = RfcReader.Parse(file);
            var model = PhysicsModel.Read(file, rfc);
            Assert.Equal(rfc.Nodes.Count(), ModelBuilder.NodeMatrices(rfc).Length);
            if (!model.HasBody)
                continue;
            models++;
            foreach (var part in model.Parts)
            {
                bodies++;
                var b = part.Body;
                Assert.Equal(b.Original.ToArray(), b.ToBytes());
                Assert.True(part.Offset >= 0, $"{e.Name}/{part.NodeName}: тело не найдено в файле");
                Assert.Equal(b.Original.ToArray(), file.AsSpan(part.Offset, b.Original.Length).ToArray());
                Assert.InRange(b.Mass, 0.001f, 5000f);
                Assert.Equal(1f, b.Factors.Sum(f => 4 / f), 2);
                var (min, max) = b.SphereBounds!.Value;
                Assert.Equal(b.CentreOfMass, Vector3.Clamp(b.CentreOfMass, min, max));
                masses.Add(b.Mass);
                // every link: a changed strength (and a rope's length) touch only that link's bytes
                for (int i = 0; i < b.Links.Count; i++)
                {
                    links++;
                    var copy = b.Clone();
                    int at = copy.LinkOffset(i);
                    copy.SetLink(i, strength: b.Links[i].Strength == 0.5f ? 0.25f : 0.5f);
                    if (b.Links[i].IsRope)
                    {
                        ropes++;
                        copy.SetLink(i, length: b.Links[i].MaxDistance + 10);
                    }
                    var bytes = copy.ToBytes();
                    var orig = b.Original;
                    for (int k = 0; k < bytes.Length; k++)
                        if (bytes[k] != orig[k])
                            Assert.True(k - at is >= 28 and < 36, $"{e.Name}/{part.NodeName}: связь {i}, байт {k - at}");
                    Assert.Equal(PhysicsBody.Parse(bytes).Links[i], copy.Links[i]);
                }
            }
            foreach (var slot in model.Materials)
            {
                slots++;
                Assert.True(slot.Offset >= 0, $"{e.Name}/{slot.Name}: материал не найден");
                Assert.Equal(PhysicsMaterials.Bytes(slot.Code), file.AsSpan(slot.Offset, 4).ToArray());
            }
        }
        output.WriteLine($"моделей с телами {models}, тел {bodies}, материалов {slots}, связей {links} (тросов {ropes}), масса {masses.Min():0.###}…{masses.Max():0.###} кг");
        Assert.True(ropes > 10);
        Assert.True(bodies > 300);
    }

    [SkippableFact]
    public void Project_physics_patches_only_its_bytes_and_goes_into_a_mod()
    {
        var install = RealGame.Require();
        using var game = GameData.Open(install);
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("Project"), "Физика в моде", install);
        var door = new AssetPath("Objects.rpk", "arenadoor01");
        var original = game.Read(door);
        var model = PhysicsModel.Read(original);
        var part = Assert.Single(model.Parts);
        Assert.Equal(48.841f, part.Body.Mass, 2);
        Assert.Equal(2, part.Body.Links.Count);

        var set = new PhysicsEditSet();
        var body = part.Body.Clone();
        body.SetMass(10);
        Assert.True(set.SetBody(door, part, body));
        Assert.False(set.SetBody(door, part, body));
        Assert.True(body.SetCentreOfMass(body.ParticleMiddle));
        Assert.True(set.SetBody(door, part, body));
        var slot = Assert.Single(model.Materials);
        Assert.True(set.SetCode(door, slot, "wod"));
        Assert.Throws<ArgumentException>(() => set.SetCode(door, slot, "wood1"));
        PhysicsEdits.Save(project, set);
        var loaded = PhysicsEdits.Load(project);
        var edit = Assert.Single(loaded.Models);
        Assert.Equal(10f, Assert.Single(edit.Bodies).Mass);
        Assert.Equal("масса: 1, центр масс: 1, материалы: 1", PhysicsEdits.Describe(edit));

        var built = PhysicsEdits.Build(original, edit);
        Assert.Equal(original.Length, built.Length);
        var differing = Enumerable.Range(0, original.Length).Where(i => original[i] != built[i]).ToList();
        // inverse mass (4), factors (≤16), material code (≤4): nothing else
        Assert.InRange(differing.Count, 4, 24);
        Assert.All(differing, i => Assert.True(i - part.Offset is >= 4 and < 8 or >= 56 and < 72 || i - slot.Offset is >= 0 and < 4, $"байт {i}"));
        var again = PhysicsModel.Read(built);
        Assert.Equal(10f, again.Parts[0].Body.Mass, 3);
        Assert.Equal("wod", again.Materials[0].Code);
        Assert.True(Vector3.Distance(part.Body.ParticleMiddle, again.Parts[0].Body.CentreOfMass) < 0.01f);

        // the door's stop (its rope): longer — only its 4 bytes; refused below the standing distance; into the set
        var ropeIndex = part.Body.Links.FindIndex(l => l.IsRope);
        Assert.Equal(122.02f, part.Body.Links[ropeIndex].MaxDistance, 2);
        // in the model its corner is where the rope is held: the leaf swings as far to both sides (0.9.50), 96° in all
        Assert.Equal(0f, part.Body.RestDistance(part.Body.Links[ropeIndex]), 1);
        Assert.Equal(48f, part.Swing(part.Body.Links[ropeIndex], 122.02f)!.Value, 1);
        var stop = part.Body.Clone();
        Assert.Throws<ArgumentException>(() => stop.SetLink(ropeIndex, length: 0.5f));
        stop.SetLink(ropeIndex, length: 150, softness: 0.3f);
        var ropeSet = new PhysicsEditSet();
        Assert.True(ropeSet.SetBody(door, part, stop));
        var ropeEdit = Assert.Single(Assert.Single(Assert.Single(ropeSet.Models).Bodies).Links!);
        Assert.Equal((ropeIndex, 150f, (float?)null, 0.3f), (ropeEdit.Link, ropeEdit.Length!.Value, ropeEdit.Strength, ropeEdit.Softness!.Value));
        Assert.Equal("связи: 1", PhysicsEdits.Describe(ropeSet.Models[0]));
        var ropeBuilt = PhysicsEdits.Build(original, ropeSet.Models[0]);
        int linkAt = part.Offset + part.Body.LinkOffset(ropeIndex);
        var ropeDiff = Enumerable.Range(0, original.Length).Where(i => original[i] != ropeBuilt[i]).ToList();
        Assert.InRange(ropeDiff.Count, 2, 8);
        Assert.All(ropeDiff, i => Assert.True(i - linkAt is >= 28 and < 32 or >= 36 and < 40, $"байт {i}"));
        Assert.Equal(150f, PhysicsModel.Read(ropeBuilt).Parts[0].Body.Links[ropeIndex].MaxDistance);
        var problems = new List<string>();
        var bad = new PhysicsModelEdit { Package = door.Package, Entry = door.Entry, Bodies = [new PhysicsBodyEdit { Body = 0, Links = [new PhysicsLinkEdit { Link = ropeIndex, Length = 0.5f }] }] };
        PhysicsEdits.Apply(original, bad, problems);
        Assert.Contains("Длина троса", Assert.Single(problems));
        Assert.True(ropeSet.SetBody(door, part, part.Body.Clone()));
        Assert.Empty(ropeSet.Models);

        // back to the game's: the change goes away
        var back = again.Parts[0].Body.Clone();
        Assert.True(set.SetBody(door, part, part.Body.Clone()));
        Assert.True(set.SetCode(door, slot, slot.Code));
        Assert.Empty(set.Models);
        Assert.True(back.Mass > 0);

        // into a mod and back from the player's game
        var content = ModBuilder.Collect(game, project);
        var level = Assert.Single(content.Levels);
        Assert.Equal(door, level.Target);
        Assert.StartsWith("Физика модели «arenadoor01»", level.Title);
        var mod = ModPackage.Open(ModBuilder.Build(game, project.Id, new ModInfo("Физика"), content, t.Sub("physics.eckmod")).File);
        var change = Assert.Single(mod.Manifest.Changes);
        Assert.Equal("arenadoor01", change.Entry);
        var plan = ModInstaller.Plan(game, [mod]);
        Assert.True(plan.CanInstall, string.Join("; ", plan.Problems));
        using var archive = RpkArchive.Open(Path.Combine(install.Directory, "Objects.rpk"));
        var made = Assert.Single(plan.Overrides).BuildItems(archive).Single(i => i.Name == "arenadoor01");
        using var ms = new MemoryStream();
        made.Data.CopyTo(ms);
        Assert.Equal(built, ms.ToArray());

        // an empty set removes the file
        PhysicsEdits.Save(project, new PhysicsEditSet());
        Assert.False(File.Exists(project.ScenePath(PhysicsEdits.File)));
        Assert.Empty(PhysicsEdits.BuildModels(game, project));
    }

    /// <summary>Gravity, resistance and friction of the whole world (0.9.49): the exe has the game's numbers where the kit changes them.</summary>
    [SkippableFact]
    public void The_worlds_numbers_are_where_the_exe_keeps_them()
    {
        using var t = new TempDir();
        var install = RealGame.Require();
        var project = EckProject.Create(t.Sub("p"), "Мир", install);
        Assert.True(WorldPhysics.Load(project).IsEmpty);
        // the game's own numbers are no change
        var same = new WorldPhysics { Gravity = 9.81f, Resistance = 57.4f, Friction = 0.75f };
        Assert.Empty(same.Patches());
        var w = new WorldPhysics { Gravity = 1.62f, Resistance = 20, Friction = 0.02f };
        WorldPhysics.Save(project, w);
        var patches = WorldPhysics.Build(project);
        Assert.Equal(["PH-resistance", "PH-gravity", "PH-friction"], patches.Select(p => p.Id));
        var exe = File.ReadAllBytes(install.ExePath);
        Assert.Null(Eck.Core.Playtest.ExePatching.Check(exe, patches));
        Assert.Equal(-980.665f, BinaryPrimitives.ReadSingleLittleEndian(exe.AsSpan((int)patches[1].Offset)));
        Assert.Equal(-162f, BinaryPrimitives.ReadSingleLittleEndian(patches[1].Patched), 0.001f);
        // the resistance: at the game's number the three speeds are the game's; less of it — more is left at all three
        var game = WorldPhysics.Left(WorldPhysics.Game.Resistance);
        Assert.Equal((0.426, 0.25, 0.05), (Math.Round(game.Fast, 3), Math.Round(game.Middle, 3), Math.Round(game.Slow, 3)));
        Assert.Equal(0.51f, WorldPhysics.SlidesOver(WorldPhysics.Game.Friction), 2);
        var left = WorldPhysics.Left(20);
        Assert.Equal(0.8f, left.Fast, 0.0001f);
        Assert.True(left.Fast > left.Middle && left.Middle > left.Slow && left.Slow > 0.05f);
        output.WriteLine($"сопротивление 20 %: {left}; {string.Join("; ", patches.Select(p => p.What))}");
        Assert.Throws<ArgumentOutOfRangeException>(() => new WorldPhysics { Friction = -1 }.Patches());
        WorldPhysics.Save(project, new WorldPhysics());
        Assert.False(File.Exists(project.ScenePath(WorldPhysics.File)));
    }

    /// <summary>The density (0.9.49): the volume of a part's mesh — known for the kit's own box, there for the game's things.</summary>
    [SkippableFact]
    public void A_density_is_the_mass_over_the_volume_of_the_mesh()
    {
        using var t = new TempDir();
        using var game = GameData.Open(RealGame.Require());
        var project = EckProject.Create(t.Sub("p"), "Плотность", game.Install);
        var box = OwnModels.AddShape(game, project, new ShapeSizes { Kind = ShapeKind.Box, Width = 100, Height = 50, Depth = 40 }, null, null, "Коробка");
        box.Mass = 20;
        var file = OwnModels.Build(game, project, box).File;
        var made = PhysicsModel.Read(RfcWriter.Write(file));
        var volume = PhysicsVolume.Of(file, Assert.Single(made.Parts))!.Value;
        Assert.True(volume.Closed);
        Assert.Equal(200, volume.Litres, 0.01f);
        Assert.Equal(100, PhysicsVolume.Density(made.Parts[0].Body.Mass, volume.Litres), 0.1f);
        Assert.Equal(20, PhysicsVolume.Mass(100, volume.Litres), 0.01f);

        int bodies = 0, known = 0, closed = 0;
        var densities = new List<float>();
        foreach (var entry in game.Package("Objlib.rpk").Entries)
        {
            var path = new AssetPath("Objlib.rpk", entry.Name);
            var data = game.Read(path);
            if (!RfcReader.LooksLikeRfc(data))
                continue;
            var rfc = RfcReader.Parse(data);
            foreach (var part in PhysicsModel.Read(data, rfc).Parts)
            {
                bodies++;
                if (PhysicsVolume.Of(rfc, part) is not { } v)
                    continue;
                known++;
                closed += v.Closed ? 1 : 0;
                Assert.True(float.IsFinite(v.Litres) && v.Litres > 0);
                if (float.IsFinite(part.Body.Mass))
                    densities.Add(PhysicsVolume.Density(part.Body.Mass, v.Litres));
            }
        }
        densities.Sort();
        output.WriteLine($"Objlib.rpk: тел {bodies}, объём есть у {known}, замкнутых {closed}; плотность: середина {densities[densities.Count / 2]:0}, 10–90 % {densities[densities.Count / 10]:0}–{densities[densities.Count * 9 / 10]:0} кг/м³");
        Assert.True(known > bodies * 0.95);
    }
}
