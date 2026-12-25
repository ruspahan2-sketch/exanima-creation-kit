using System.Buffers.Binary;
using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Formats.Rdb;
using Eck.Core.Items;
using Eck.Core.Levels;
using Xunit.Abstractions;
using static Eck.Core.Tests.FactoryRecipeTests;

namespace Eck.Core.Tests;

/// <summary>How the game makes a weapon of a recipe: <see cref="Forge"/>, <see cref="GameRandom"/>, <see cref="LoadedPart"/> (0.9.46).</summary>
public class ForgeTests(ITestOutputHelper output)
{
    private static FactoryVariant Piece(string model, int weight = 100) => new(model, weight);

    private static byte[] Part(uint flags, uint a, uint b, byte quality = 128, byte wear = 0, byte dirt = 0, byte spread = 0,
        (byte Material, byte Pattern, byte Gloss, byte Colour, byte Rule)[]? materials = null, params byte[] pieces)
    {
        var p = new byte[96];
        BinaryPrimitives.WriteUInt32LittleEndian(p, flags);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), a);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(8), b);
        (p[12], p[13], p[14], p[15]) = (quality, wear, dirt, spread);
        for (int k = 0; k < (materials?.Length ?? 0); k++)
            (p[16 + 8 * k], p[18 + 8 * k], p[19 + 8 * k], p[20 + 8 * k], p[23 + 8 * k]) =
                (materials![k].Material, materials[k].Pattern, materials[k].Gloss, materials[k].Colour, materials[k].Rule);
        pieces.CopyTo(p, 0x50);
        return p;
    }

    [Fact]
    public void The_generator_is_the_games()
    {
        var r = new GameRandom(1);
        Assert.Equal((float)(0x8088406 * Math.Pow(2, -32)), r.Next());
        uint second = unchecked(0x8088406u * 0x8088405u + 1);
        Assert.Equal((int)((ulong)second * 32 >> 32), r.Below(32));
        var zero = new GameRandom(0);
        Assert.Equal((float)Math.Pow(2, -32), zero.Next()); // from nothing it still goes on
    }

    [Fact]
    public void A_stored_weapon_is_taken_as_it_is_and_a_random_one_is_the_same_each_time()
    {
        var recipe = FactoryRecipe.Parse(Recipe(1, [("Steel", [new FactoryChoice(12, 0, 3, 5)]), ("Grip", [new FactoryChoice(7, 0, 0, 0)])],
        [
            new Slot("Grip", Piece("a"), Piece("b"), Piece("c")),
            new Slot("Blade", Piece("d"), Piece("e")) { Parent = 1 },
            new Slot("Pommel", Piece("f")) { Parent = 1 },
        ]));
        var stored = Forge.Look(recipe, Part(0x10000011, 5, 6, quality: 255, wear: 51, dirt: 102,
            materials: [(21, 0, 0x88, 0x6C, 5), (8, 0, 0x8F, 0x57, 5)], pieces: [3, 9, 0]), example: 77);
        Assert.False(stored.Example);
        Assert.Equal([3, 2, 0], stored.Choices); // a number past the last piece is the last one, 0 — the slot is empty
        Assert.Equal([(21, 0x6C, 9 / 16f), (8, 0x57, 1f)], stored.Materials.Select(m => (m.Material, m.Colour, m.Gloss)));
        Assert.Equal((1f, 0.2f, 0.4f), (stored.Quality, stored.Wear, stored.Dirt));
        Assert.Equal(6u, stored.PatternSeed);
        Assert.All(stored.Turns, t => Assert.InRange(t, -MathF.PI * 2, MathF.PI * 2));

        var plain = Part(0x11, 0, 0, spread: 0xDB);
        Assert.True(Forge.DrawnAnew(plain));
        var one = Forge.Look(recipe, plain, example: 77);
        Assert.True(one.Example);
        Assert.Equal(one.Key, Forge.Look(recipe, plain, example: 77).Key);
        Assert.NotEqual(one.Key, Forge.Look(recipe, plain, example: 78).Key);
        Assert.All(one.Choices, c => Assert.InRange(c, 1, 3));
        Assert.Equal((12, 3), (one.Materials[0].Material, one.Materials[0].Colour)); // the colour the recipe names
        Assert.Equal(7, one.Materials[1].Material);
        Assert.True(Forge.Look(recipe, null, example: 0).Example); // an item without the part at all
    }

    [Fact]
    public void Pieces_go_in_pairs_and_leave_slots_empty()
    {
        var recipe = FactoryRecipe.Parse(Recipe(2, [("Steel", [new FactoryChoice(12, 0, 3, 5)])],
        [
            new Slot("Grip", Piece("plain"), Piece("long") with { Pair = 1 }),
            new Slot("Guard", Piece("small"), Piece("for the long") with { Pair = 1 }) { Parent = 1 },
            new Slot("Blade", Piece("full") with { Excludes = 0x8 }, Piece("with a cut")) { Parent = 1 },
            new Slot("Cut", Piece("fuller")) { Parent = 3, Flags = 1 },
            new Slot("Tassel", Piece("tassel")) { Parent = 1, Chance = 30 },
        ], "long grip"));
        int pairs = 0, tassels = 0;
        const int tries = 400;
        for (uint seed = 1; seed <= tries; seed++)
        {
            var c = Forge.Look(recipe, Part(0x11, seed * 7919, seed), 1).Choices;
            Assert.False(c[0] == 1 && c[1] == 2, "гарда для длинной рукояти на обычной");
            Assert.Equal(c[2] == 1 ? 0 : 1, c[3]); // the full blade has no fuller
            pairs += c[0] == 2 && c[1] == 2 ? 1 : 0;
            tassels += c[4];
        }
        Assert.InRange(pairs, tries / 8, tries / 2);
        Assert.InRange(tassels, tries / 5, tries * 2 / 5);
    }

    [Fact]
    public void Changes_move_the_points_as_in_the_game()
    {
        static Vector3 One(FactoryChange c, float draw, Vector3 at)
        {
            var p = new[] { at };
            Forge.Change(p, c, draw);
            return p[0];
        }
        static void Same(Vector3 expected, Vector3 got) => Assert.True(Vector3.Distance(expected, got) < 1e-4f, $"ждали {expected}, вышло {got}");
        var v = new Vector3(2, 10, 4);
        Assert.Equal(1.5f, new FactoryChange(1, 0.5f, 0, 0, 0).Factor(1));
        Assert.Equal(1 / 1.5f, new FactoryChange(1, 0.5f, 0, 0, 0).Factor(-1));
        Same(v * 1.5f, One(new FactoryChange(0x001, 0.5f, 0, 0, 0), 1, v));
        Same(new Vector3(2, 14, 4), One(new FactoryChange(0x201, 0.5f, 2, 0, 0), 1, v)); // Y about 2
        Same(new Vector3(3, 10, 6), One(new FactoryChange(0x501, 0.5f, 0, 0, 0), 1, v)); // X and Z
        Same(new Vector3(2, 11.5f, 4), One(new FactoryChange(0x202, 0.5f, 2, 3, 0), 1, v)); // beyond the span: carried by half of it
        Same(new Vector3(2, 3.5f, 4), One(new FactoryChange(0x202, 0.5f, 2, 3, 0), 1, new Vector3(2, 3, 4))); // within it: scaled
        Same(new Vector3(2, -10, 4), One(new FactoryChange(0x10202, 0.5f, 2, 3, 0), 1, new Vector3(2, -10, 4))); // only the upper side
        Same(new Vector3(2, -11.5f, 4), One(new FactoryChange(0x202, 0.5f, 2, 3, 0), 1, new Vector3(2, -10, 4)));
        // tapered: the farther along Y, the narrower
        var narrow = One(new FactoryChange(0x203, 1, 0, 0, 0), 1, v);
        Assert.Equal(10, narrow.Y);
        Assert.InRange(narrow.X, 0.5f, 1.2f);
        // thickened outside a core of 3 about the axis Y
        Same(new Vector3(6, 1, 0), One(new FactoryChange(0x505, 0.5f, 0, 3, 0), 1, new Vector3(5, 1, 0)));
        Same(new Vector3(2, 1, 0), One(new FactoryChange(0x505, 0.5f, 0, 3, 0), 1, new Vector3(2, 1, 0)));
        // bent sideways: the root stays, the tip leaves the line, the length nearly holds
        var bend = new FactoryChange(0x404, 1, 0, 0, 0);
        Same(Vector3.Zero, One(bend, 1, Vector3.Zero));
        var tip = One(bend, 1, new Vector3(0, 30, 0));
        Assert.True(tip.Z < -5 && tip.Length() is > 27 and < 30.1f, tip.ToString());
        Same(new Vector3(0, 30, 0), One(bend, 0, new Vector3(0, 30, 0)));
    }

    [Fact]
    public void Pieces_stand_on_one_another()
    {
        var recipe = FactoryRecipe.Parse(Recipe(2, [("Steel", [new FactoryChoice(12, 0, 3, 5)])],
        [
            new Slot("Grip", Piece("cube") with { Lift = 20 }) { Position = new Vector3(0, 5, 0), Scale = new Vector3(1, 2, 1) },
            new Slot("Neck") { Parent = 1, Position = new Vector3(100, 0, 0) },
            new Slot("Head", Piece("cube")) { Parent = 2, Attach = 5, Position = new Vector3(0, 3, 0) },
            new Slot("Side", Piece("cube")) { Parent = 1, Position = new Vector3(4, 1, 0), Scale = new Vector3(-1, 1, 1) },
            new Slot("Cut", Piece("no model")) { Parent = 1, Flags = 1 },
            new Slot("Lost", Piece("missing")) { Parent = 1 },
        ]));
        var look = Forge.Look(recipe, Part(0x10000011, 1, 1, pieces: [1, 0, 1, 1, 1, 1]), 1);
        var cube = Synth.Cube();
        var mesh = Forge.Mesh(recipe, look, n => n == "cube" ? cube : null);
        Assert.Equal(["cube", "cube", "cube"], mesh.Pieces);
        Assert.Equal((24, 24, 24, 108), (mesh.Positions.Length, mesh.Normals.Length, mesh.Uvs.Length, mesh.Indices.Length));
        (Vector3 Min, Vector3 Max) Box(int piece) => (mesh.Positions.Skip(8 * piece).Take(8).Aggregate(Vector3.Min), mesh.Positions.Skip(8 * piece).Take(8).Aggregate(Vector3.Max));
        Assert.Equal((new Vector3(-1, 3, -1), new Vector3(1, 7, 1)), Box(0));
        // the empty neck is passed over: the head stands on the grip's upper side (1) + 3, twice as high as the grip is stretched, + 5
        Assert.Equal((new Vector3(-1, 12, -1), new Vector3(1, 14, 1)), Box(1));
        // by the lift of the grip (20 → 2): (4, 1 + 2, 0) stretched the same way
        Assert.Equal((new Vector3(3, 10, -1), new Vector3(5, 12, 1)), Box(2));
        // a mirrored piece still faces outwards
        for (int t = 0; t < mesh.Indices.Length; t += 3)
        {
            var (a, b, c) = (mesh.Indices[t], mesh.Indices[t + 1], mesh.Indices[t + 2]);
            var face = Vector3.Cross(mesh.Positions[b] - mesh.Positions[a], mesh.Positions[c] - mesh.Positions[a]);
            Assert.True(Vector3.Dot(face, mesh.Normals[a]) > 0, $"треугольник {t / 3}");
        }
        Assert.All(mesh.Uvs, uv => Assert.True(uv.X is >= 0.5f and <= 1f && uv.Y is >= 0.25f and <= 1f, uv.ToString()));

        var sheets = Forge.Sheets(recipe, look);
        Assert.Equal(["cube", "cube", "cube", "no model", "missing"], sheets.Select(s => s.Model));
        Assert.True(sheets[3].Cut);
        Assert.Equal((0.875f, 1f, 4), (sheets[0].Width, sheets[0].Stretch, sheets[0].Layers.Count));
    }

    /// <summary>
    /// The proof of the port: the game keeps in its levels weapons it drew itself — the seeds and what came out. From
    /// the same seeds the kit draws the same pieces, materials and dyes; the rest were put together by the game's
    /// authors by hand or by older recipes.
    /// </summary>
    [SkippableFact]
    public void The_weapons_the_game_drew_itself_come_out_the_same()
    {
        using var game = GameData.Open(RealGame.Require());
        var db = LevelObjects.Globals.Load(game).Database;
        int drawn = 0, same = 0;
        void Try(string model, byte[] part)
        {
            uint flags = BinaryPrimitives.ReadUInt32LittleEndian(part);
            if ((flags & 0x30000000) != 0x10000000 || BinaryPrimitives.ReadUInt32LittleEndian(part.AsSpan(4)) == 0 || FactoryRecipe.Load(game, model) is not { } recipe)
                return;
            var seeds = (byte[])part.Clone();
            BinaryPrimitives.WriteUInt32LittleEndian(seeds, flags & 0x0FFFFFFF);
            seeds[15] = 0;
            var kept = Forge.Look(recipe, part, 1);
            var made = Forge.Look(recipe, seeds, 1);
            drawn++;
            if (kept.Choices.SequenceEqual(made.Choices) && kept.Materials.Take(4).Select(m => (m.Material, m.Colour)).SequenceEqual(made.Materials.Take(4).Select(m => (m.Material, m.Colour))))
                same++;
        }
        foreach (var e in db.Entries)
            if (db.Model(e.Id) is ['@', ..] && db.Part(e.Id, RdbPart.Weapon) is { } part)
                Try(db.Model(e.Id)!, part);
        foreach (var level in LevelScene.FindLevels(game))
        {
            RdbDatabase? own = null;
            try
            {
                own = new LevelDocument(level, game.Read(level)).File.ObjectDb?.Templates is { } t ? RdbDatabase.Parse(t) : null;
            }
            catch (InvalidDataException)
            {
            }
            foreach (var e in own?.Entries ?? [])
                if (own!.Model(e.Id) is ['@', ..] && own.Part(e.Id, RdbPart.Weapon) is { } part)
                    Try(own.Model(e.Id)!, part);
        }
        output.WriteLine($"сохранённых игрой оружий {drawn}, из тех же зёрен вышли такими же {same}");
        Assert.True(drawn >= 140 && same >= 120, $"{same} из {drawn}");
    }

    [Fact]
    public void A_level_template_takes_its_kind_from_the_source_and_keeps_its_look()
    {
        static byte[] Garment(string model, uint seed, byte quality, byte colour)
        {
            var p = new byte[ItemStats.ApparelPartSize];
            ObjectDbTests.Name(model).CopyTo(p, 0);
            p[Apparel.PiecesAt] = quality; // stands for "how it is worn"
            BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(Apparel.SeedAt), seed);
            p[Apparel.QualityAt] = quality;
            (p[Apparel.MaterialsAt + 1], p[Apparel.MaterialsAt + 4], p[Apparel.MaterialsAt + 8]) = (1, 1, colour);
            return p;
        }
        static byte[] Base(string name, uint source) => ObjectDbTests.Cat(ObjectDbTests.Name(name), ObjectDbTests.U32s(0, source));
        var objects = RdbDatabase.Parse(ObjectDbTests.Database(
            (5, 0, [(RdbPart.Base, Base("Shirt", 0)), (RdbPart.Apparel, Garment("shirt b", 0, 10, 7))]),
            (6, 0, [(RdbPart.Base, Base("Sword", 0)), (RdbPart.Item, ObjectDbTests.Cat(ObjectDbTests.Name("@New"), new byte[24])), (RdbPart.Weapon, Part(0x21, 0, 0))]),
            (7, 0, [(RdbPart.Base, Base("Relic", 0)), (RdbPart.Apparel, Garment("relic", 0xFFFFFFFF, 200, 9))])));
        var level = RdbDatabase.Parse(ObjectDbTests.Database(
            (1, 0, [(RdbPart.Base, Base("Shirt", 5)), (RdbPart.Apparel, Garment("shirt a", 33, 20, 200))]),
            (2, 0, [(RdbPart.Base, Base("Sword", 6)), (RdbPart.Item, ObjectDbTests.Cat(ObjectDbTests.Name("@Old"), new byte[24])), (RdbPart.Weapon, Part(0x10000011, 8, 9, pieces: [4, 5]))]),
            (3, 0, [(RdbPart.Base, Base("Own", 0)), (RdbPart.Apparel, Garment("own", 1, 30, 40))]),
            (4, 0, [(RdbPart.Base, Base("Shirt", 5)), (RdbPart.Apparel, Garment("shirt a", 0xFFFFFFFF, 20, 200))]),
            (8, 0, [(RdbPart.Base, Base("Relic", 7)), (RdbPart.Apparel, Garment("copy", 5, 50, 60))])));
        const uint own = 0x80000000;

        var shirt = Apparel.Of(own | 1, level, objects)!;
        Assert.Equal(("shirt b", (byte)20, 33u, 200), (shirt.Model, shirt.Quality, shirt.Seed, shirt.Layers[0].Colour));
        Assert.Equal(10ul, shirt.Pieces[1]);
        Assert.Equal(("shirt b", 7), (Apparel.Of(5, level, objects)!.Model, Apparel.Of(5, null, objects)!.Layers[0].Colour));
        Assert.Equal(("own", 40), (Apparel.Of(own | 3, level, objects)!.Model, Apparel.Of(own | 3, level, objects)!.Layers[0].Colour));
        // a copy marked as unique takes everything, a unique source gives its seed and state
        Assert.Equal((0u, 7), (Apparel.Of(own | 4, level, objects)!.Seed, Apparel.Of(own | 4, level, objects)!.Layers[0].Colour));
        var relic = Apparel.Of(own | 8, level, objects)!;
        Assert.Equal(("relic", 0xFFFFFFFF, (byte)200, 60), (relic.Model, relic.Seed, relic.Quality, relic.Layers[0].Colour));
        Assert.Null(Apparel.Of(own | 2, level, objects));
        Assert.Null(Apparel.Of(own | 1, null, objects));
        Assert.Null(Apparel.Of(0x40000005, level, objects));

        var sword = LoadedPart.Of(own | 2, RdbPart.Weapon, level, objects)!;
        Assert.Equal(0x10000021u, BinaryPrimitives.ReadUInt32LittleEndian(sword)); // the kind — the source's, the choice — its own
        Assert.Equal((8u, 9u, 4, 5), (BinaryPrimitives.ReadUInt32LittleEndian(sword.AsSpan(4)), BinaryPrimitives.ReadUInt32LittleEndian(sword.AsSpan(8)), sword[0x50], sword[0x51]));
        Assert.Equal("@New", RdbDatabase.Text16(LoadedPart.Of(own | 2, RdbPart.Item, level, objects)));
        Assert.Null(LoadedPart.Of(own | 9, RdbPart.Item, level, objects));
    }
}
