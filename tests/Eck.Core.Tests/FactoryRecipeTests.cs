using System.Numerics;
using System.Text;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Items;
using Eck.Core.Levels;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Weapons the game assembles from parts: <see cref="FactoryRecipe"/> (Factories.rpk → Components.rpk).</summary>
public sealed class FactoryRecipeTests(ITestOutputHelper output)
{
    /// <summary>Bytes of a slot as a recipe has them.</summary>
    internal sealed record Slot(string Name, params FactoryVariant[] Variants)
    {
        public uint Flags { get; init; }
        public Vector3 Position { get; init; }
        public Vector3 Turn { get; init; }
        public Vector3 Scale { get; init; } = Vector3.One;
        public FactoryChange[] Changes { get; init; } = [];
        public byte Chance { get; init; } = 100;
        public byte Parent { get; init; }
        public byte Attach { get; init; }
    }

    /// <summary>A recipe file with the given groups of materials and slots.</summary>
    internal static byte[] Recipe(int version, (string Name, FactoryChoice[] Choices)[] groups, Slot[] slots, params string[] marks)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        void Name(string s) => w.Write(Encoding.Latin1.GetBytes(s.PadRight(16, '\0')));
        void Three(Vector3 v)
        {
            w.Write(v.X);
            w.Write(v.Y);
            w.Write(v.Z);
        }
        w.Write(FactoryRecipe.Magic | (uint)version);
        w.Write(new byte[6 * 4]);
        w.Write(256u);
        w.Write(512u);
        w.Write(0u);
        w.Write((uint)groups.Length);
        foreach (var (name, choices) in groups)
        {
            Name(name);
            for (int k = 0; k < 8; k++)
            {
                var c = k < choices.Length ? choices[k] : default;
                w.Write([c.Material, c.Rarity, c.Colour, c.Rule]);
            }
            w.Write((byte)choices.Length);
            w.Write(new byte[7]);
        }
        w.Write((uint)slots.Length);
        foreach (var s in slots)
        {
            w.Write(s.Flags);
            Name(s.Name);
            Three(s.Position);
            Three(s.Turn);
            Three(s.Scale);
            foreach (var f in new[] { 0.5f, 0.25f, 0.5f, 0.75f, 0.125f })
                w.Write(f);
            for (int k = 0; k < 3; k++)
            {
                var c = k < s.Changes.Length ? s.Changes[k] : default;
                w.Write(c.Flags);
                w.Write(c.Amount);
                w.Write(c.At);
                w.Write(c.Span);
                if (version == 0)
                    continue;
                w.Write(c.Second);
                w.Write(new byte[8]);
            }
            w.Write([s.Chance, s.Parent, (byte)0, s.Attach]);
            w.Write((uint)s.Variants.Length);
            foreach (var v in s.Variants)
            {
                Name(v.Model);
                w.Write(v.Groups);
                w.Write(new byte[14]);
                w.Write([(byte)v.Weight, v.Pair]);
                w.Write(v.Excludes);
                w.Write(v.Flags);
                if (version == 2)
                    w.Write([0, (byte)v.Lift, 0, 0]);
            }
        }
        w.Write((uint)marks.Length);
        foreach (var m in marks)
            Name(m);
        return ms.ToArray();
    }

    private static byte[] Sword(int version) => Recipe(version,
        [("Assembly", [new FactoryChoice(12, 0, 0, 0), new FactoryChoice(21, 1, 7, 5)])],
        [
            new Slot("Grip", new FactoryVariant("sword grp m01", 100), new FactoryVariant("sword grp m02", 50) { Pair = 1 })
                { Position = new Vector3(0, -1, 0), Changes = [new FactoryChange(0x201, 0.2f, -1, 0, 0.5f)] },
            new Slot("Fuller", new FactoryVariant("sword flr 01", 100) { Groups = [0, 1, 2, 3] }) { Flags = 1 },
            new Slot("Pommel", new FactoryVariant("sword pml 03", 100) { Pair = 1, Excludes = 4, Flags = 8, Lift = -3 })
                { Flags = 0x10, Position = new Vector3(0, -13, 0), Turn = new Vector3(MathF.PI, 0, 0), Scale = new Vector3(1, 0.9f, 1), Chance = 60, Parent = 1, Attach = 5 },
        ], "Fuller S");

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Recipes_of_each_version_read_to_the_last_byte(int version)
    {
        var r = FactoryRecipe.Parse(Sword(version));
        Assert.Equal((version, 256, 512), (r.Version, r.Width, r.Height));
        var group = Assert.Single(r.Groups);
        Assert.Equal("Assembly", group.Name);
        Assert.Equal([new FactoryChoice(12, 0, 0, 0), new FactoryChoice(21, 1, 7, 5)], group.Choices);
        Assert.Equal((false, true), (group.Choices[0].OwnColour, group.Choices[1].OwnColour));
        Assert.Equal(["Grip", "Fuller", "Pommel"], r.Parts.Select(p => p.Name));
        Assert.Equal([("sword grp m01", 100), ("sword grp m02", 50)], r.Parts[0].Variants.Select(v => (v.Model, v.Weight)));
        Assert.Equal([false, true, false], r.Parts.Select(p => p.IsCut));
        Assert.Equal([false, false, true], r.Parts.Select(p => p.Turns));
        Assert.Equal([0, 1, 2, 3], r.Parts[1].Variants[0].Groups);
        Assert.Equal((new Vector2(0.5f, 0.25f), new Vector2(0.5f, 0.75f), 0.125f), (r.Parts[0].UvOffset, r.Parts[0].UvScale, r.Parts[0].UvCut));
        Assert.Equal((1, 2, 0.2f, version == 0 ? 0.3f : 0.5f), (r.Parts[0].Changes[0].Kind, r.Parts[0].Changes[0].Axis, r.Parts[0].Changes[0].Amount, r.Parts[0].Changes[0].Second));
        var pommel = r.Parts[2];
        Assert.Equal((60, 1, 5), (pommel.Chance, pommel.Parent, pommel.Attach));
        Assert.Equal((1, 4, 8, version == 2 ? -3 : 0), (pommel.Variants[0].Pair, pommel.Variants[0].Excludes, pommel.Variants[0].Flags, pommel.Variants[0].Lift));
        // the grip sets the mark, the pommel follows it
        Assert.Equal([0, 1, 1], r.Parts.Select(p => (int)p.Needs));
        Assert.Equal(["Fuller S"], r.Extras);
    }

    [Fact]
    public void A_cut_short_or_foreign_file_is_refused()
    {
        var good = Sword(1);
        Assert.Throws<InvalidDataException>(() => FactoryRecipe.Parse(good.AsSpan(0, good.Length - 3)));
        Assert.Throws<InvalidDataException>(() => FactoryRecipe.Parse([.. good, 0, 0, 0, 0]));
        var foreign = (byte[])good.Clone();
        foreign[3] = 0x12;
        Assert.Throws<InvalidDataException>(() => FactoryRecipe.Parse(foreign));
        Assert.Null(FactoryRecipe.EntryOf("swordarm01"));
        Assert.Equal(new AssetPath("Factories.rpk", "falchiona1"), FactoryRecipe.EntryOf("@FalchionA1"));
    }

    /// <summary>
    /// Every recipe reads to its end; every piece has its shade, relief and first mask in ComponentTex.rpk, every piece
    /// that is no cut — its model; all 98 weapons of objdb.rdb come together in sizes of real weapons.
    /// </summary>
    [SkippableFact]
    public void Every_recipe_of_the_game_reads_and_every_assembled_item_is_made()
    {
        using var game = GameData.Open(RealGame.Require());
        var package = game.Package(FactoryRecipe.Package);
        int slots = 0;
        bool Picture(string name) => game.FindEntry(new AssetPath(FactoryRecipe.PicturesPackage, name)) != null;
        var models = new Dictionary<string, RfcFile?>(StringComparer.OrdinalIgnoreCase);
        RfcFile? Component(string name)
        {
            if (!models.TryGetValue(name, out var m))
                models[name] = m = new AssetPath(FactoryRecipe.PartsPackage, name) is var p && game.FindEntry(p) != null ? game.ReadModel(p) : null;
            return m;
        }
        foreach (var e in package.Entries)
        {
            var r = FactoryRecipe.Parse(game.Read(new AssetPath(FactoryRecipe.Package, e.Name)));
            slots += r.Parts.Count;
            foreach (var part in r.Parts)
                foreach (var v in part.Variants)
                {
                    Assert.True(Picture(v.Model + "d") && Picture(v.Model + "n") && Picture(v.Model + "m1"), $"{e.Name}: у {v.Model} нет картинок");
                    Assert.Equal(!part.IsCut, Component(v.Model) != null);
                }
        }
        Assert.Equal(106, package.Entries.Count);

        var falchion = FactoryRecipe.Load(game, "@FalchionA1")!;
        Assert.Equal(new Vector3(0, -1, 0), falchion.Parts.First(p => p.Name == "Grip").Position);
        Assert.Equal(new Vector3(0, -13, 0), falchion.Parts.First(p => p.Name == "Pommel").Position);
        Assert.Same(falchion, FactoryRecipe.Load(game, "@falchiona1")); // read once per game
        Assert.Null(FactoryRecipe.Load(game, "@нет такого"));

        var db = LevelObjects.Globals.Load(game).Database;
        var assembled = db.Entries.Select(e => e.Id).Where(id => db.Model(id) is ['@', ..]).ToList();
        Assert.True(assembled.Count >= 98, $"предметов из деталей {assembled.Count}");
        foreach (uint id in assembled)
        {
            var recipe = FactoryRecipe.Load(game, db.Model(id));
            Assert.True(recipe != null, $"{id} {db.Model(id)}: нет рецепта");
            var mesh = Forge.Mesh(recipe!, Forge.Look(recipe!, db.Part(id, Eck.Core.Formats.Rdb.RdbPart.Weapon), id), Component);
            var size = mesh.Positions.Aggregate(new Vector3(float.MinValue), Vector3.Max) - mesh.Positions.Aggregate(new Vector3(float.MaxValue), Vector3.Min);
            Assert.True(mesh.Pieces.Count > 0 && size.Y is > 25 and < 330 && size.X < 100 && size.Z < 60, $"{id} {db.Name(id)}: {size} из {string.Join(", ", mesh.Pieces)}");
        }
        output.WriteLine($"recipes 106, slots {slots}, components {models.Count}; items built from parts {assembled.Count}");
    }
}
