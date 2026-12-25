using System.Buffers.Binary;
using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rpk;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Core.Models;
using Eck.Core.Mods;
using Eck.Core.Projects;
using Xunit;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Items of the project's own (spec §7.1, 0.9.49): new records of the base, their look, kind and model, levels and mods with them.</summary>
public sealed class OwnItemsTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("eck_own_items_").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); }
        catch (IOException) { }
    }

    private static uint Find(LevelObjects.Globals globals, Func<ItemEntry, bool> what) => ItemCatalog.List(globals).First(what).Id;

    [SkippableFact]
    public void An_own_item_is_a_new_record_and_the_games_stay_as_they_are()
    {
        using var game = GameData.Open(RealGame.Require());
        var project = EckProject.Create(Path.Combine(_dir, "p"), "Свои предметы", game.Install);
        var globals = LevelObjects.Globals.Load(game);
        uint falchion = Find(globals, e => e.Title == "Falchion" && e.Model?.StartsWith('@') == true);
        var edits = new ItemEdits();
        var sword = edits.AddOwn(project, globals, falchion, "Moon Blade");
        edits.Set(sword.Id, "Moon Blade", "slash", 77);
        edits.SetDescription(sword.Id, "Moon Blade", "A blade that remembers the moon. [sq]");
        // another weapon of the recipe, held as an axe
        var recipe = FactoryRecipe.Load(game, globals.Database.Model(falchion))!;
        var part = globals.Database.Part(falchion, RdbPart.Weapon)!;
        sword.LookBytes = ThingLook.Drawn(recipe, part, 4242);
        sword.Kind = 0x012;
        edits.Save(project);
        Assert.Equal(2, ItemEdits.Load(project).Format);
        var again = ItemEdits.Load(project);
        Assert.Equal(sword.Id, again.Own!.Single().Id);
        Assert.InRange(sword.Id, ItemEdits.FirstOwn, 65535u);
        Assert.Equal(ItemEdits.FirstId(project), sword.Id);

        var problems = new List<string>();
        var original = game.Read(ItemEdits.Target);
        var (made, strings) = again.ApplyAll(original, game.Read(ItemEdits.StringsTarget), problems);
        Assert.Empty(problems);
        var (before, after) = (RdbDatabase.Parse(original), RdbDatabase.Parse(made));
        Assert.Equal(before.Entries.Count + 1, after.Entries.Count);
        Assert.Equal(sword.Id, after.Entries[^1].Id);
        foreach (var e in before.Entries)
            Assert.True(before.Record(e.Id)!.AsSpan().SequenceEqual(after.Record(e.Id)) && after.KindOf(e.Id) == e.Kind);
        // numbers ascending: the game finds a record by halves
        Assert.True(after.Entries.Zip(after.Entries.Skip(1)).All(p => p.First.Id < p.Second.Id));
        var weapon = after.Part(sword.Id, RdbPart.Weapon)!;
        Assert.Equal(77, ItemStats.ReadShown(after.Record(sword.Id)!, ItemStats.Find("slash")!));
        Assert.Equal(0x012u, WeaponKinds.Of(weapon));
        // the look is taken, the other numbers are the source's
        Assert.True(weapon.AsSpan(4, 0x2C).SequenceEqual(sword.LookBytes.AsSpan(4, 0x2C)) && weapon.AsSpan(0x50, 16).SequenceEqual(sword.LookBytes.AsSpan(0x50, 16)));
        Assert.Equal(part[0x30], weapon[0x30]);
        Assert.False(Forge.Look(recipe, weapon, 1).Example);
        Assert.Equal(sword.Name, after.Name(sword.Id));
        Assert.DoesNotContain(before.Entries, e => string.Equals(before.Name(e.Id), sword.Name, StringComparison.OrdinalIgnoreCase));
        var texts = RdbStrings.Parse(strings!);
        Assert.Equal("Moon Blade", texts.Text(BinaryPrimitives.ReadUInt32LittleEndian(after.Part(sword.Id, RdbPart.Item)!.AsSpan(20))));
        output.WriteLine($"G{sword.Id} «{sword.Name}» из G{falchion}: {after.Record(sword.Id)!.Length} байт");

        // taken out: the file is as older versions write it, or none at all
        Assert.True(again.RemoveOwn(sword.Id));
        again.Set(falchion, "Falchion", "slash", 10);
        again.Save(project);
        Assert.Equal(1, ItemEdits.Load(project).Format);
        Assert.Null(ItemEdits.Load(project).Own);
    }

    [SkippableFact]
    public void Levels_see_own_items_by_their_names_and_say_where_they_are_used()
    {
        using var game = GameData.Open(RealGame.Require());
        var project = EckProject.Create(Path.Combine(_dir, "p"), "Свои предметы", game.Install);
        var globals = LevelObjects.Globals.Load(game);
        uint goblet = Find(globals, e => e.Title == "Goblet" && e.Model?.StartsWith('@') == false);
        var edits = new ItemEdits();
        var cup = edits.AddOwn(project, globals, goblet, "Cup of the King");
        // an own model that moves, as every thing of the game does
        var shape = OwnModels.AddShape(game, project, new ShapeSizes { Kind = ShapeKind.Column, Width = 9, Height = 16, Depth = 9 }, "mtlbrassuw01", "mtlbrassuw01", "Кубок короля");
        shape.Mass = 1;
        OwnModels.Update(project, shape);
        cup.Model = shape.Name;
        edits.Save(project);
        Assert.True(ItemEdits.Show(game, project));
        Assert.False(ItemEdits.Show(game, project));
        var seen = LevelObjects.Globals.Load(game);
        Assert.Equal("Cup of the King", ItemCatalog.Title(seen, cup.Id));
        Assert.Contains(ItemCatalog.List(seen), e => e.Id == cup.Id && e.Model == shape.Name);

        var level = new LevelDocument(StartRoomLevel.ProjectSource, StartRoomLevel.EditableFile(game, seen));
        Assert.Equal(0, ItemEdits.CountIn(level.File, cup.Id));
        level.AddInstance(cup.Id, Matrix4x4.CreateTranslation(8100, 5, 3800), "кубок");
        Assert.Equal(1, ItemEdits.CountIn(level.File, cup.Id));
        var thing = LevelObjects.Read(level.File, seen)[^1];
        Assert.Equal(("Cup of the King", shape.Name), (thing.Title, thing.Model));
        project.SaveLevel(StartRoomLevel.ProjectSource, level.Write(), 1);
        Assert.Equal("стартовая комната — 1", Assert.Single(ItemEdits.UsesOf(game, project, cup.Id)));

        // the files of the game are what they were; without the project the base is the game's
        Assert.False(RdbDatabase.Parse(game.Read(ItemEdits.Target)).Contains(cup.Id));
        Assert.True(ItemEdits.Show(game, (EckProject?)null));
        Assert.False(LevelObjects.Globals.Load(game).Database.Contains(cup.Id));
    }

    [SkippableFact]
    public void A_mod_brings_own_items_and_two_mods_do_not_mix_theirs()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        uint falchion = Find(globals, e => e.Title == "Falchion");
        uint goblet = Find(globals, e => e.Title == "Goblet");
        ModPackage Mod(string name, string id, string title, uint from, uint? number = null)
        {
            var project = EckProject.Create(Path.Combine(_dir, name), name, game.Install);
            var edits = new ItemEdits();
            var own = edits.AddOwn(project, globals, from, title);
            if (number is { } n)
            {
                edits.Items.Single().Id = own.Id = n;
            }
            edits.Save(project);
            var file = Path.Combine(_dir, name + ".eckmod");
            var content = ModBuilder.Collect(game, project);
            Assert.Contains("1 свой предмет", ModBuilder.ItemsTitle(content.Items!));
            ModBuilder.Build(game, id, new ModInfo(name, "test"), content, file);
            return ModPackage.Open(file);
        }
        var one = Mod("Первый", "a", "Moon Blade", falchion);
        var plan = ModInstaller.Plan(game, [one]);
        Assert.Empty(plan.Problems);
        uint first = one.Items!.Own!.Single().Id;
        Assert.Empty(ModInstaller.Plan(game, [one, Mod("Второй", "b", "Sun Blade", falchion, first + 1)]).Problems);
        // another thing under the same number: told, not mixed
        var clash = ModInstaller.Plan(game, [one, Mod("Третий", "c", "Star Cup", goblet, first)]);
        Assert.Contains("под одним номером", Assert.Single(clash.Problems));
        output.WriteLine(clash.Problems[0]);
    }

    /// <summary>An item with a model of its author's own: the mod carries the model, the installer adds it to the player's Objects.rpk beside the game's.</summary>
    [SkippableFact]
    public void A_mod_with_an_own_items_own_model_adds_it_to_the_games_objects()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        uint goblet = Find(globals, e => e.Title == "Goblet");
        var project = EckProject.Create(Path.Combine(_dir, "Кубок"), "Кубок", game.Install);
        var shape = OwnModels.AddShape(game, project, ShapeSizes.Default(ShapeKind.Column) with { Width = 14, Height = 22, Depth = 14 }, null, null, "Кубок короля");
        var edits = new ItemEdits();
        var cup = edits.AddOwn(project, globals, goblet, "Cup of the King");
        cup.Model = shape.Name;
        edits.Save(project);
        var file = Path.Combine(_dir, "Кубок.eckmod");
        ModBuilder.Build(game, project.Id, new ModInfo("Кубок"), ModBuilder.Collect(game, project), file);
        var mod = ModPackage.Open(file);
        Assert.Equal(ModManifest.ItemsFormat, mod.Manifest.Format);
        var change = Assert.Single(mod.Manifest.Changes, c => c.Package.Equals(LevelObjects.Library, StringComparison.OrdinalIgnoreCase));
        Assert.Equal((ModChangeKind.Add, shape.Name), (change.Kind, change.Entry));

        var plan = ModInstaller.Plan(game, [mod]);
        Assert.True(plan.CanInstall, string.Join("; ", plan.Problems));
        var objects = Assert.Single(plan.Overrides, o => o.PackageFileName.Equals(LevelObjects.Library, StringComparison.OrdinalIgnoreCase));
        using var archive = RpkArchive.Open(Path.Combine(game.Install.Directory, LevelObjects.Library));
        var items = objects.BuildItems(archive).ToList();
        Assert.Equal(archive.Entries.Count + 1, items.Count);
        using var ms = new MemoryStream();
        items.Single(i => i.Name == shape.Name).Data.CopyTo(ms);
        var model = Eck.Core.Models.ModelBuilder.Build(RfcReader.Parse(ms.ToArray()));
        Assert.Equal(22, model.Size.Y, 0.1f);
        // the thing lies and falls as the game's goblet does: its mass
        var bodies = Eck.Core.Physics.PhysicsModel.Read(ms.ToArray());
        var gameGoblet = Eck.Core.Physics.PhysicsModel.Read(game.Read(new AssetPath(LevelObjects.Library, globals.Database.Model(goblet)!)));
        Assert.Equal(gameGoblet.TotalMass, bodies.TotalMass, 0.01f);
        output.WriteLine($"{mod.Manifest.Changes.Count} изменений; {change.Title}; масса {bodies.TotalMass:0.###} кг");
    }
}
