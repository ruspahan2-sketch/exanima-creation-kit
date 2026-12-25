using System.Buffers.Binary;
using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;
using Eck.Core.Items;
using Eck.Core.Levels;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>What creatures wear and hold (0.9.46): <see cref="Apparel"/>, <see cref="Wardrobe"/>, <see cref="Dyes"/>, <see cref="HeldItem"/>.</summary>
public class WardrobeTests(ITestOutputHelper output)
{
    private static Apparel Thing(string model, params (int Part, int Layer, byte Pieces, byte Covers)[] on)
    {
        var pieces = new ulong[Apparel.BodyParts + 1];
        var covers = new ulong[Apparel.BodyParts + 1];
        foreach (var (part, layer, p, c) in on)
        {
            pieces[part] |= (ulong)p << (8 * layer);
            covers[part] |= (ulong)c << (8 * layer);
        }
        return new Apparel(model, pieces, covers, 128, 0, 0, 1, []);
    }

    /// <summary>A model with nodes named PPVV… hanging one on another: (name, parent from 1; 0 — a branch of its own).</summary>
    private static RfcFile Model(params (string Name, uint Parent)[] nodes)
    {
        var chunk = new RfcNodesChunk();
        foreach (var (name, parent) in nodes)
            chunk.Nodes.Add(new RfcNode { ChunkType = RfcChunkTypes.NodeMesh, Name = Name16.From(name), Parent = parent, Matrix = [1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0] });
        var file = new RfcFile();
        file.Chunks.Add(chunk);
        return file;
    }

    [Fact]
    public void A_garment_reads_from_its_part()
    {
        var part = new byte[ItemStats.ApparelPartSize];
        ObjectDbTests.Name("Shirt A").CopyTo(part, 0);
        BinaryPrimitives.WriteUInt64LittleEndian(part.AsSpan(Apparel.PiecesAt + 8 * 8), 0x0300);   // the chest, second layer
        BinaryPrimitives.WriteUInt64LittleEndian(part.AsSpan(Apparel.CoversAt + 8 * 8), 0x8000);
        BinaryPrimitives.WriteUInt32LittleEndian(part.AsSpan(Apparel.SeedAt), 77);
        (part[Apparel.QualityAt], part[Apparel.QualityAt + 1], part[Apparel.QualityAt + 2]) = (255, 255, 102);
        byte[] layers = [1, 1, 3, 1, 1, 0, 0, 0, 0xCA, 0, 0, 5, 0, 2, 13, 1, 0, 0, 0, 0, 3, 0, 0, 5];
        layers.CopyTo(part, Apparel.MaterialsAt);
        var a = Apparel.Read(part)!;
        Assert.Equal(("Shirt A", 1, 77u), (a.Model, a.Layer, a.Seed));
        Assert.Equal("shirt a", a.ModelPath.Entry);
        Assert.Equal((0x0300ul, 0x8000ul, 0ul), (a.Pieces[9], a.Covers[9], a.Pieces[8]));
        Assert.Equal([new ApparelLayer(1, 3, 1, 0xCA, true), new ApparelLayer(2, 13, 13, 3, false)], a.Layers); // no material named — the first of its class
        Assert.Equal((1f, 0.28f), (a.Damage, MathF.Round(a.DirtAmount, 4)));
        var (at, wear) = a.Offsets;
        Assert.All(new[] { at.X, at.Y, wear.X, wear.Y }, x => Assert.True(x is >= -0.5f and <= 0.5f && MathF.Abs(x * 512 - MathF.Round(x * 512)) < 1e-3f));
        Assert.Equal((at, wear), Forge.Offsets(77)); // weapons start their patterns the same way
        Assert.Null(Apparel.Read(part[..500]));
        Assert.Null(Apparel.Read(new byte[ItemStats.ApparelPartSize]));
    }

    [Fact]
    public void Outer_things_cut_the_inner_ones_and_hide_the_body()
    {
        // a shirt on the chest, the right shoulder and upper arm: a whole cut, and one without the bit a waistcoat covers
        var shirt = Thing("shirt", (9, 0, 0x7, 0xC0), (11, 0, 0x3, 0xC0), (12, 0, 0x3, 0xC0));
        var shirtModel = Model(("0900a", 0), ("1100a", 1), ("1200a", 2), ("0901b", 0), ("1100b", 4), ("1200b", 5));
        var alone = Wardrobe.Dress([(shirt, shirtModel)]);
        Assert.Equal([(9, 0), (11, 1), (12, 2)], alone.Pieces.Select(p => (p.Part, p.Node)));
        Assert.Equal(HairUnderHat.Whole, alone.Hair);
        Assert.Equal([11, 12], alone.HiddenParts.Order()); // the skin under it is not drawn; the chest is — its left side is bare

        // the bit is covered: the shirt takes its other cut, all of it still seen at the edges
        var under = Wardrobe.Dress([(Thing("waistcoat", (9, 2, 0x7, 0x01)), Model(("0900c", 0))), (shirt, shirtModel)]);
        Assert.Equal([(1, 9, 3), (1, 11, 4), (1, 12, 5), (0, 9, 0)], under.Pieces.Select(p => (p.Item, p.Part, p.Node)));

        // a coat over the chest and the shoulder hides those pieces of the shirt; its sleeve stays
        var coat = Wardrobe.Dress([(Thing("coat", (9, 2, 0x7, 0xC1), (11, 2, 0x3, 0xC0)), Model(("0900c", 0), ("1100c", 1))), (shirt, shirtModel)]);
        Assert.Equal([(1, 12, 5), (0, 9, 0), (0, 11, 1)], coat.Pieces.Select(p => (p.Item, p.Part, p.Node)));

        // hats: bit 0 on the head under the first layer — short hair, bit 1 — none
        Assert.Equal(HairUnderHat.Short, Wardrobe.Dress([(Thing("cap", (10, 0, 0x1, 0x01)), Model(("1000", 0)))]).Hair);
        Assert.Equal(HairUnderHat.None, Wardrobe.Dress([(Thing("helm", (10, 0, 0x1, 0x03)), Model(("1000", 0)))]).Hair);
        Assert.Empty(Wardrobe.Dress([]).Pieces);
        Assert.Equal((9, 12, 19), (Wardrobe.PartOf("0912x"), Wardrobe.CodeOf("0912x"), Wardrobe.PartOf("coat")));
    }

    [Fact]
    public void Dyes_are_the_games_palette()
    {
        for (int hue = 0; hue < 32; hue++)
            for (int shade = 1; shade < 8; shade++)
            {
                var light = Dyes.Colour(hue * 8 + shade - 1);
                var dark = Dyes.Colour(hue * 8 + shade);
                Assert.True(MathF.Max(light.X, MathF.Max(light.Y, light.Z)) >= MathF.Max(dark.X, MathF.Max(dark.Y, dark.Z)) - 1e-4f, $"{hue}/{shade}");
            }
        // the first hue is grey: from nearly white to black
        var white = Dyes.Colour(0);
        Assert.True(white.X > 0.9f && white.X == white.Y && white.Y == white.Z, white.ToString());
        Assert.Equal(Vector3.Zero, Dyes.Colour(7));
        Assert.Equal(Dyes.Colour(3), Dyes.Colour(256 + 3));
    }

    [Fact]
    public void Things_are_held_by_their_kind()
    {
        static HeldItem Held(int hand, HeldKind kind, uint cls) => new(hand, kind, "x", cls, 1);
        uint Style(params HeldItem[] items) => HeldItem.StyleOf(items);
        var sword = Held(0, HeldKind.Weapon, 0x11);
        Assert.Equal(0u, Style());
        Assert.Equal(1u, Style(sword));
        Assert.Equal(0x10u, Style(Held(0, HeldKind.Weapon, 0x22)));
        Assert.Equal(0x20u, Style(Held(0, HeldKind.Weapon, 0x421)));
        Assert.Equal(0x30u, Style(Held(0, HeldKind.Weapon, 0x521)));
        Assert.Equal(0x40u, Style(Held(0, HeldKind.Weapon, 0x32)));
        Assert.Equal(0x100u, Style(sword, Held(1, HeldKind.Shield, 0)));
        Assert.Equal(3u, Style(sword, Held(1, HeldKind.Torch, 0x11)));
        Assert.Equal(4u, Style(sword, Held(1, HeldKind.Weapon, 0x11)));
        Assert.Equal(0x10010001u, Style(Held(0, HeldKind.Torch, 0x11)));
        Assert.Equal(0x10010100u, Style(Held(0, HeldKind.Torch, 0x11), Held(1, HeldKind.Shield, 0)));

        var body = new BodySkeleton();
        body.Rest[16] = Matrix4x4.CreateTranslation(30, 100, 0);
        body.Rest[18] = Matrix4x4.CreateTranslation(56, 100, 0);
        Assert.Equal((17, new Vector3(-12, -1.5f, 6)), (sword.On(body, 1, 1).Bone, sword.On(body, 1, 1).Place.Translation));
        Assert.Equal(new Vector3(-13, -2, 6) * 1.1f, Held(0, HeldKind.Weapon, 0x22).On(body, 1, 1.1f).Place.Translation);
        Assert.Equal((18, new Vector3(11, -2, 2)), (Held(0, HeldKind.Weapon, 0x33).On(body, 1, 1).Bone, Held(0, HeldKind.Weapon, 0x33).On(body, 1, 1).Place.Translation));
        Assert.Equal(new Vector3(-27.5f, -7, 9), sword.On(body, 4, 1.5f).Place.Translation); // an ogre has a grip of its own
        Assert.Equal((16, new Vector3(26, 0, 0)), (Held(1, HeldKind.Shield, 0).On(body, 1, 1).Bone, Held(1, HeldKind.Shield, 0).On(body, 1, 1).Place.Translation));
        Assert.Equal(18, Held(1, HeldKind.Torch, 0).On(body, 1, 1).Bone);
        Assert.Equal(1.05f, HeldItem.SizeOf(BodyBuild.Plain with { Height = -1 }));
    }

    /// <summary>The game's sets of motions for armed people: two hands raise the weapon, a torch is held high, ogres have a set of their own.</summary>
    [SkippableFact]
    public void Armed_people_stand_as_the_game_makes_them()
    {
        using var game = GameData.Open(RealGame.Require());
        var motions = HumanoidMotions.Load(game)!;
        var skeleton = BodySkeleton.From(game.ReadModel(new AssetPath("Resource.rpk", "humanbase.rfc")));
        Vector3 Hand(uint style, int bone) => skeleton.Pose(motions.Idle("Default", style)!)[bone].Translation;
        Assert.Same(motions.Find("Default", "Idle"), motions.Find("Default", "Idle", 0));
        float down = Hand(0, 17).Y;
        Assert.InRange(MathF.Abs(Hand(1, 17).Y - down), 0, 8);
        Assert.True(Hand(0x10, 17).Y > down + 25, $"двуручный: кисть {Hand(0x10, 17).Y:0} против {down:0}");
        Assert.True(Hand(0x40, 18).Y > down + 25, $"древковое: {Hand(0x40, 18).Y:0}");
        Assert.True(Hand(3, 18).Y > down + 40, $"факел: {Hand(3, 18).Y:0}");
        // the shield's other sets change only blows; an ogre's "One Handed" is its own, golems hold differently from people
        Assert.Same(motions.Find("Default", "Idle", 0x100), motions.Find("Default", "Idle", 0x300));
        Assert.NotSame(motions.Find("Default", "Attack Mid", 1), motions.Find("Ogre", "Attack Mid", 1));
        Assert.NotSame(motions.Find("Default", "Idle", 0x40), motions.Find("Golem", "Idle", 0x40));
        // a torch in the right hand: the set below "One Handed"
        Assert.NotSame(motions.Find("Default", "Idle", 1), motions.Find("Default", "Idle", 0x10010001));
        output.WriteLine($"кисти: пусто {down:0}, двуручный {Hand(0x10, 17).Y:0}, древковое {Hand(0x40, 18).Y:0}, факел {Hand(3, 18).Y:0} см");
    }

    /// <summary>Every garment of objdb.rdb and everything the creatures of the levels wear and hold is found and goes on.</summary>
    [SkippableFact]
    public void Everything_worn_and_held_in_the_levels_is_found()
    {
        using var game = GameData.Open(RealGame.Require());
        var db = LevelObjects.Globals.Load(game).Database;
        var models = new Dictionary<string, RfcFile?>(StringComparer.OrdinalIgnoreCase);
        RfcFile? File(Apparel a)
        {
            if (!models.TryGetValue(a.Model, out var m))
                models[a.Model] = m = game.FindEntry(a.ModelPath) != null ? game.ReadModel(a.ModelPath) : null;
            return m;
        }
        int dressed = 0, worn = 0, own = 0, held = 0, armed = 0;
        var lost = new HashSet<string>();
        foreach (var path in LevelScene.FindLevels(game))
        {
            LevelDocument doc;
            try
            {
                doc = new LevelDocument(path, game.Read(path));
            }
            catch (InvalidDataException)
            {
                continue;
            }
            if (doc.CreatureBase is not { } people)
                continue;
            var level = doc.File.ObjectDb?.Templates is { } t ? RdbDatabase.Parse(t) : null;
            foreach (var e in people.Entries.Where(e => e.Size > 0))
            {
                var record = people.Record(e.Id)!;
                if (!CharacterRecord.IsValid(record))
                    continue;
                var things = new List<(Apparel, RfcFile)>();
                foreach (uint reference in CharacterRecord.Worn(record))
                {
                    if (Apparel.Of(reference, level, db) is not { } a)
                        continue;
                    worn++;
                    if (File(a) is not { } file)
                    {
                        lost.Add(a.Model);
                        continue;
                    }
                    things.Add((a, file));
                    // the level's own dyes are not those of the source
                    if ((reference & 0x80000000) != 0 && LoadedPart.SourceOf(reference & 0x3FFFFFFF, level!) is > 0 and var source && Apparel.Of(source, null, db) is { } plain &&
                        !plain.Layers.Select(l => l.Colour).SequenceEqual(a.Layers.Select(l => l.Colour)))
                        own++;
                }
                if (things.Count > 0)
                {
                    Assert.NotEmpty(Wardrobe.Dress(things).Pieces);
                    dressed++;
                }
                var hands = new[] { 0, 1 }.Select(h => HeldItem.Of(CharacterRecord.Hand(record, h), h, level, db)).OfType<HeldItem>().ToList();
                held += hands.Count;
                armed += HeldItem.StyleOf(hands) != 0 ? 1 : 0;
                foreach (var h in hands)
                    Assert.True(h.BuiltFromParts ? FactoryRecipe.Load(game, h.Model) != null : game.FindEntry(new AssetPath(LevelObjects.Library, h.Model)) != null, $"{path.Entry}: {h.Model}");
            }
        }
        output.WriteLine($"одетых {dressed}, вещей {worn} (со своими красками {own}), без модели: {string.Join(", ", lost)}; в руках {held}, вооружённых {armed}");
        Assert.Empty(lost);
        Assert.True(dressed > 180 && worn > 900 && own > worn / 2 && held > 350 && armed > 300);
    }
}
