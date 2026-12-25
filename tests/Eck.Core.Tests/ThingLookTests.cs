using System.Buffers.Binary;
using Eck.Core.Characters;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Items;
using Eck.Core.Levels;
using Xunit.Abstractions;
using static Eck.Core.Tests.FactoryRecipeTests;

namespace Eck.Core.Tests;

/// <summary>Changing a weapon's pieces, materials and dyes, a garment's dyes, the state of both (<see cref="ThingLook"/>, 0.9.47).</summary>
public class ThingLookTests(ITestOutputHelper output)
{
    private static FactoryVariant Piece(string model) => new(model, 100);

    private static FactoryRecipe Sword() => FactoryRecipe.Parse(Recipe(1,
        [("Assembly", [new FactoryChoice(12, 0, 3, 5), new FactoryChoice(21, 0, 0, 0)]), ("Grip", [new FactoryChoice(7, 0, 0, 0)])],
        [
            new Slot("Grip", Piece("a"), Piece("b")) { Changes = [new FactoryChange(0x201, 0.2f, 0, 0, 0.5f)] },
            new Slot("Blade", Piece("full") with { Excludes = 4 }, Piece("cut")) { Parent = 1 },
            new Slot("Fuller", Piece("f1"), Piece("f2")) { Parent = 2, Flags = 1 },
        ]));

    private static byte[] Plain(uint a = 0, uint b = 0, uint flags = 0x11)
    {
        var p = new byte[96];
        BinaryPrimitives.WriteUInt32LittleEndian(p, flags);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), a);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(8), b);
        (p[12], p[13], p[14], p[15]) = (160, 64, 64, 0xDB);
        return p;
    }

    private static void Same(ForgedWeapon a, ForgedWeapon b)
    {
        Assert.Equal(a.Choices, b.Choices);
        Assert.Equal(a.Draws, b.Draws);
        Assert.Equal(a.Turns, b.Turns);
        Assert.Equal(a.Materials.Take(ThingLook.GroupsMax).Select(m => (m.Material, m.Colour, m.Gloss)), b.Materials.Take(ThingLook.GroupsMax).Select(m => (m.Material, m.Colour, m.Gloss)));
        Assert.InRange(Math.Abs(a.Quality - b.Quality) + Math.Abs(a.Wear - b.Wear) + Math.Abs(a.Dirt - b.Dirt), 0, 0.01);
    }

    [Fact]
    public void A_weapon_drawn_by_chance_is_kept_as_it_is_seen()
    {
        var recipe = Sword();
        for (uint example = 1; example < 60; example++)
        {
            var seen = Forge.Look(recipe, Plain(), example);
            var kept = ThingLook.Fixed(recipe, Plain(), example);
            Assert.False(Forge.DrawnAnew(kept));
            Assert.Equal(0x10000011u, BinaryPrimitives.ReadUInt32LittleEndian(kept));
            Same(seen, Forge.Look(recipe, kept, example: 999)); // no example any more: the item's own
            Assert.Equal(kept, ThingLook.Fixed(recipe, kept, 999));
        }
    }

    [Fact]
    public void Pieces_materials_and_state_change_one_at_a_time()
    {
        var recipe = Sword();
        var start = ThingLook.Fixed(recipe, Plain(), 5);
        var before = Forge.Look(recipe, start, 1);

        var full = ThingLook.WithPiece(recipe, ThingLook.WithPiece(recipe, start, 1, slot: 1, piece: 2), 1, slot: 2, piece: 2);
        Assert.Equal((2, 2), (Forge.Look(recipe, full, 1).Choices[1], Forge.Look(recipe, full, 1).Choices[2]));
        Assert.Equal((1, 0), (Forge.Look(recipe, ThingLook.WithPiece(recipe, full, 1, 1, 1), 1).Choices[1], Forge.Look(recipe, ThingLook.WithPiece(recipe, full, 1, 1, 1), 1).Choices[2])); // the full blade has no fuller
        Assert.Equal(0, Forge.Look(recipe, ThingLook.WithPiece(recipe, full, 1, 2, 0), 1).Choices[2]);
        Assert.Equal(before.Draws, Forge.Look(recipe, full, 1).Draws);
        Assert.Throws<ArgumentOutOfRangeException>(() => ThingLook.WithPiece(recipe, start, 1, 1, 3));

        var brass = Forge.Look(recipe, ThingLook.WithMaterial(recipe, start, 1, group: 0, material: 21, colour: 0x6C), 1);
        Assert.Equal((21, 0x6C, before.Materials[0].Gloss), (brass.Materials[0].Material, brass.Materials[0].Colour, brass.Materials[0].Gloss));
        Assert.Equal(before.Materials[1], brass.Materials[1]);
        var dyed = Forge.Look(recipe, ThingLook.WithMaterial(recipe, start, 1, group: 1, material: null, colour: 9), 1);
        Assert.Equal((before.Materials[1].Material, 9), (dyed.Materials[1].Material, dyed.Materials[1].Colour));

        var worn = Forge.Look(recipe, ThingLook.WithWeaponState(recipe, start, 1, 1f, 0.5f, 0f), 1);
        Assert.Equal((1f, 128 / 255f, 0f), (worn.Quality, worn.Wear, worn.Dirt));
        Assert.Equal(before.Choices, worn.Choices);

        var other = ThingLook.Drawn(recipe, start, 77);
        Same(Forge.Look(recipe, other, 1), Forge.Look(recipe, ThingLook.Drawn(recipe, start, 77), 1));
        Assert.Equal((before.Quality, before.Wear, 77u), (Forge.Look(recipe, other, 1).Quality, Forge.Look(recipe, other, 1).Wear, Forge.Look(recipe, other, 1).FirstSeed));
        Assert.False(Forge.DrawnAnew(other));
    }

    [Fact]
    public void A_garment_is_dyed_layer_by_layer()
    {
        var part = new byte[ItemStats.ApparelPartSize];
        ObjectDbTests.Name("shirt").CopyTo(part, 0);
        byte[] layers = [1, 1, 3, 1, 0, 0, 0, 0, 7, 0, 0, 1, 2, 2, 10, 1, 7, 0, 0, 0, 8, 0, 0, 0];
        layers.CopyTo(part, Apparel.MaterialsAt);
        part[Apparel.QualityAt + 3] = 0x93;

        var red = ThingLook.WithLayer(part, 0, null, 0xE4);
        var a = Apparel.Read(red)!;
        Assert.Equal((1, 0xE4, 7, 8), (a.Layers[0].Material, a.Layers[0].Colour, a.Layers[1].Material, a.Layers[1].Colour)); // the class's first material is named now
        Assert.Equal(5, red[Apparel.MaterialsAt + 11]);
        Assert.Equal(1, red[Apparel.MaterialsAt]); // only a dye: the layers stay alike
        var steel = ThingLook.WithLayer(red, 1, 12, null);
        Assert.Equal((12, 8), (Apparel.Read(steel)!.Layers[1].Material, Apparel.Read(steel)!.Layers[1].Colour));
        Assert.Equal((0, 5), (steel[Apparel.MaterialsAt + 12], steel[Apparel.MaterialsAt + 23]));
        Assert.Throws<ArgumentException>(() => ThingLook.WithLayer(part, 2, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ThingLook.WithLayer(part, 8, 1, 1));

        var state = ThingLook.WithGarmentState(part, 0.5f, 1f, 0f);
        Assert.Equal([128, 255, 0, 0], state.Skip(Apparel.QualityAt).Take(4).Select(b => (int)b));
        // nothing else moved
        Assert.Equal(4, Enumerable.Range(0, part.Length).Count(i => part[i] != state[i]) + (part[Apparel.QualityAt + 2] == 0 ? 1 : 0));
    }

    /// <summary>
    /// The numbers of the tooltip: for the weapons the game stored with their look, the kit reckons from the source's
    /// numbers, the pieces, their changes and the state the same as the game did (the others — the source was changed by
    /// the game's authors since).
    /// </summary>
    [SkippableFact]
    public void The_numbers_of_an_assembled_weapon_come_out_as_in_the_game()
    {
        using var game = Eck.Core.Assets.GameData.Open(RealGame.Require());
        var db = LevelObjects.Globals.Load(game).Database;
        int all = 0, same = 0;
        // weight, balance, impact, thrust, kind; slash, crush, pierce; the other side
        int[] numbers = [0x30, 0x31, 0x32, 0x33, 0x34, 0x37, 0x38, 0x39, 0x3A, 0x3D, 0x3E, 0x3F];
        foreach (var path in LevelScene.FindLevels(game))
        {
            RdbDatabase? own;
            try
            {
                own = new LevelDocument(path, game.Read(path)).File.ObjectDb?.Templates is { } t ? RdbDatabase.Parse(t) : null;
            }
            catch (InvalidDataException)
            {
                continue;
            }
            foreach (var e in own?.Entries ?? [])
            {
                if (own!.Model(e.Id) is not ['@', ..] || own.Part(e.Id, RdbPart.Weapon) is not { } part || Forge.DrawnAnew(part) ||
                    LoadedPart.SourceOf(e.Id, own) is not (> 0 and var source) || db.Part(source, RdbPart.Weapon) is not { } plain ||
                    FactoryRecipe.Load(game, db.Model(source)) is not { } recipe)
                    continue;
                var made = ThingLook.WithNumbers(recipe, part, 1, plain);
                all++;
                same += numbers.All(at => made[at] == part[at]) ? 1 : 0;
            }
        }
        output.WriteLine($"оружий со своим видом {all}, все числа такие же у {same}");
        Assert.True(all >= 140 && same >= 120, $"{same} из {all}");
    }

    /// <summary>
    /// A thing of one creature of exanima01 changes twice: the first time — another one wears the same — it becomes the
    /// creature's own, then changes in place; the other keeps the old one.
    /// </summary>
    [SkippableFact]
    public void One_creatures_thing_changes_and_nobody_elses()
    {
        using var game = Eck.Core.Assets.GameData.Open(RealGame.Require());
        var db = LevelObjects.Globals.Load(game).Database;
        var doc = new LevelDocument(StoryStart.Level, game.Read(StoryStart.Level));
        var original = doc.Write();
        // two creatures in clothes of the level; the other gets the first one's things
        var dressed = doc.Creatures.Where(c => doc.CharacterOf(c) is { } r && CharacterRecord.Worn(r).Any(w => (w & 0x80000000) != 0 && Apparel.Of(w, doc.LevelTemplates, db) != null)).ToList();
        var (one, other) = (dressed[0], dressed[1]);
        doc.SetCharacter(other, CharacterRecord.WithWorn(doc.CharacterOf(other)!, CharacterRecord.Worn(doc.CharacterOf(one)!)));
        output.WriteLine($"одетых {dressed.Count}");
        int tables = doc.LevelTemplates!.Entries.Count;

        void Dye(int colour)
        {
            var record = doc.CharacterOf(one)!;
            int k = CharacterRecord.Worn(record).FindIndex(w => (w & 0x80000000) != 0 && Apparel.Of(w, doc.LevelTemplates, db) != null);
            uint reference = CharacterRecord.Worn(record)[k];
            var t = doc.LevelTemplates!;
            var changed = TemplateRecord.WithPart(t.Record(reference & 0x3FFFFFFF)!, RdbPart.Apparel,
                ThingLook.WithLayer(t.Part(reference & 0x3FFFFFFF, RdbPart.Apparel)!, 0, null, colour));
            doc.SetCreatureThing(one, reference, changed, t.KindOf(reference & 0x3FFFFFFF), (r, fresh) =>
            {
                var worn = CharacterRecord.Worn(r);
                worn[k] = fresh;
                return CharacterRecord.WithWorn(r, worn);
            }, "Краска");
        }
        int ColourOf(RfcCreature c) =>
            CharacterRecord.Worn(doc.CharacterOf(c)!).Where(w => (w & 0x80000000) != 0).Select(w => Apparel.Of(w, doc.LevelTemplates, db)).OfType<Apparel>().First().Layers[0].Colour;

        int plain = ColourOf(other);
        Dye(0xE4);
        Assert.Equal((0xE4, plain), (ColourOf(one), ColourOf(other)));
        Assert.Equal((tables + 1, 2), (doc.LevelTemplates!.Entries.Count, doc.Edits)); // one more edit, one new template
        Dye(0x0A);
        Assert.Equal((0x0A, plain), (ColourOf(one), ColourOf(other)));
        Assert.Equal((tables + 1, 3), (doc.LevelTemplates!.Entries.Count, doc.Edits)); // its own now: in place
        Dye(0x0A);
        Assert.Equal(3, doc.Edits); // nothing changed
        // the file reads back the same
        var back = new LevelDocument(StoryStart.Level, doc.Write());
        Assert.Equal(0x0A, CharacterRecord.Worn(back.CharacterOf(back.Creatures[doc.Creatures.ToList().IndexOf(one)])!)
            .Where(w => (w & 0x80000000) != 0).Select(w => Apparel.Of(w, back.LevelTemplates, db)).OfType<Apparel>().First().Layers[0].Colour);
        doc.Undo();
        Assert.Equal(0xE4, ColourOf(one));
        doc.Undo();
        Assert.Equal(plain, ColourOf(one));
        doc.Undo();
        Assert.True(original.AsSpan().SequenceEqual(doc.Write()));
    }

    /// <summary>All the game's assembled weapons, kept as they are seen, come out the same from the stored look.</summary>
    [SkippableFact]
    public void Every_weapon_of_the_game_can_be_kept_as_it_is_seen()
    {
        using var game = Eck.Core.Assets.GameData.Open(RealGame.Require());
        var db = LevelObjects.Globals.Load(game).Database;
        int kept = 0;
        foreach (uint id in db.Entries.Select(e => e.Id).Where(id => db.Model(id) is ['@', ..]))
        {
            var recipe = FactoryRecipe.Load(game, db.Model(id))!;
            var part = db.Part(id, RdbPart.Weapon)!;
            Assert.True(recipe.Parts.Count <= 16, $"{db.Name(id)}: гнёзд {recipe.Parts.Count}");
            Same(Forge.Look(recipe, part, id), Forge.Look(recipe, ThingLook.Fixed(recipe, part, id), 1));
            kept++;
        }
        output.WriteLine($"оружий {kept}");
        Assert.True(kept >= 98);
    }
}
