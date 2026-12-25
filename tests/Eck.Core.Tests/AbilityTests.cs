using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Eck.Core.Abilities;
using Eck.Core.Ai;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfi;
using Eck.Core.Game;
using Eck.Core.Levels;
using Eck.Core.Mods;
using Eck.Core.Playtest;
using Eck.Core.Powers;
using Eck.Core.Projects;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Abilities of a project's own (<see cref="AbilityEdits"/>, 0.9.52): files, faults, what the module of the game reads, trees, icons, mods.</summary>
public sealed class AbilityTests(ITestOutputHelper output)
{
    private static OwnAbility Ready(string key) => AbilityTemplates.All.First(t => t.Key == key).Make();

    private static string Json(OwnAbility a) => JsonSerializer.Serialize(a, EckJson.Options);

    [Fact]
    public void Every_ready_ability_can_go_into_the_game_and_reads_back_as_written()
    {
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("Project"), "Способности", null);
        var all = new List<OwnAbility>();
        foreach (var template in AbilityTemplates.All.Where(x => x.Key != "empty"))
        {
            var a = template.Make();
            a.Number = AbilityEdits.NextNumber(all, a.Domain);
            Assert.DoesNotContain(AbilityEdits.Problems(a), p => p.Fatal);
            AbilityEdits.Save(project, a);
            all.Add(a);
        }
        var problems = new List<string>();
        var read = AbilityEdits.Load(project, problems);
        Assert.Empty(problems);
        Assert.Equal(all.OrderBy(a => a.Domain).ThenBy(a => a.Number).Select(Json), read.Select(Json));
        // the empty one is only a beginning: it waits for its first block
        Assert.Contains(AbilityEdits.Problems(Ready("empty")), p => p.Fatal && p.Text.Contains("ничего не делает"));

        // what the module reads (eck_abilities.c, «Load»): every step leads into its own ability
        var lines = Encoding.Latin1.GetString(AbilityEdits.Compile(read)).TrimEnd('\n').Split('\n');
        output.WriteLine(string.Join("\n", lines));
        Assert.Equal("eck-abilities 1", lines[0]);
        int at = 1;
        foreach (var a in read)
        {
            Assert.StartsWith($"ability {a.Identity:x} kind {(int)a.Kind} cost ", lines[at++]);
            // (what the game's window of skills says of a move of the body)
            Assert.Equal(a.IsMove, lines[at - 1].Contains(" move "));
            for (int k = 0; k < (a.IsMove ? 4 : 0); k++)
                Assert.StartsWith(new[] { "name ", "about ", "key ", "keyen " }[k], lines[at++]);
            for (int i = 0; i < a.Nodes.Count; i++, at++)
            {
                var words = lines[at].Split(' ');
                Assert.Equal(("step", "who", "next", "other"), (words[0], words[2], words[4], words[6]));
                Assert.InRange(int.Parse(words[5]), -1, a.Nodes.Count - 1);
                Assert.InRange(int.Parse(words[7]), -1, a.Nodes.Count - 1);
                Assert.Equal("abcdef", string.Concat(Enumerable.Range(0, 6).Select(k => words[8 + k * 2])));
            }
        }
        Assert.Equal(at, lines.Length);
        // «Три раза»: from the last block «ещё раз» goes back to the second
        var chain = read.First(a => a.Name == "Цепь ударов");
        Assert.Equal((1, 5), (chain.Nodes[4].Other, chain.Nodes.Count));
    }

    [Fact]
    public void A_fault_is_named_and_keeps_an_ability_out_of_the_game()
    {
        string Fatal(Action<OwnAbility> spoil, string key = "chain")
        {
            var a = Ready(key);
            spoil(a);
            var ready = AbilityEdits.Ready([a], []);
            var fatal = AbilityEdits.Problems(a).FirstOrDefault(p => p.Fatal);
            Assert.Equal(fatal == null, ready.Count == 1);
            return fatal?.Text ?? "";
        }
        Assert.Equal("", Fatal(_ => { }));
        // a ring that has no pause would hold the game for ever; «Повторить» counts, a pause gives the game its time
        Assert.Contains("по кругу", Fatal(a => a.Nodes[2].Next = 1));
        Assert.Equal("", Fatal(a => a.Nodes[3].Next = 1));
        Assert.Contains("которого нет", Fatal(a => a.Nodes[0].Next = 77));
        Assert.Contains("не дальше — от 0,5 до 40", Fatal(a => a.Nodes[0]["range"] = 400));
        Assert.Contains("не из списка", Fatal(a => a.Nodes[0]["whom"] = 9));
        Assert.Contains("не известен", Fatal(a => a.Nodes[1].Kind = "explode"));
        Assert.Contains("ничего не делает", Fatal(a => a.Start = 0));
        Assert.Contains("Название", Fatal(a => a.Name = " "));
        Assert.Contains("Название", Fatal(a => a.Name = new string('я', AbilityEdits.NameMax + 1)));
        Assert.Contains("Описание", Fatal(a => a.Description = "中文"));
        Assert.Contains("фокуса", Fatal(a => a.Cost = float.NaN));
        Assert.Contains("движения рук", Fatal(a => a.Hands = 12));
        Assert.Contains("такой силы в игре нет", Fatal(a =>
        {
            a.Nodes[1].Kind = "power";
            a.Nodes[1]["power"] = 0x299;
        }).ToLowerInvariant());
        Assert.Contains("латиница", Fatal(a => a.Nodes[2].SetText("script", "Привет;"), "tame"));
        Assert.Contains("имя звука", Fatal(a => a.Nodes[2].SetText("sound", "../../x"), "dash"));
        // what will not work as meant is told, and goes into the game all the same
        var lost = Ready("dash");
        lost.Nodes[0].Next = 3;
        Assert.Contains(AbilityEdits.Problems(lost), p => !p.Fatal && p.Text.Contains("«Рывок к цели» дело не дойдёт"));
        var blind = Ready("dash");
        blind.Start = 2;
        blind.Nodes.RemoveAt(0);
        Assert.Contains(AbilityEdits.Problems(blind), p => !p.Fatal && p.Text.Contains("блока «Найти цель» нет"));
    }

    [Fact]
    public void Numbers_are_those_the_game_has_not_and_a_strange_file_is_left_out()
    {
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("Project"), "Номера", null);
        Assert.DoesNotContain(PowerCatalog.All, p => AbilityEdits.IsOwn(p.Identity));
        var all = new List<OwnAbility>();
        for (int i = OwnAbility.FirstNumber; i <= OwnAbility.LastNumber; i++)
        {
            Assert.Equal(i, AbilityEdits.NextNumber(all, PowerDomain.Force));
            all.Add(new OwnAbility { Number = i });
        }
        Assert.Throws<InvalidOperationException>(() => AbilityEdits.NextNumber(all, PowerDomain.Force));
        Assert.Equal(OwnAbility.FirstNumber, AbilityEdits.NextNumber(all, PowerDomain.Mind));

        var good = Ready("dash");
        AbilityEdits.Save(project, good);
        void Strange(string name, Action<OwnAbility> change)
        {
            var a = Ready("dash");
            change(a);
            File.WriteAllText(project.ScenePath($"abilities/{name}.json"), Json(a));
        }
        Strange("a-of-the-game", a => a.Number = 1);
        Strange("b-the-same", _ => { });
        Strange("c-newer", a => (a.Number, a.Format) = (20, 99));
        Strange("d-body", a => a.Domain = PowerDomain.Body);
        File.WriteAllText(project.ScenePath("abilities/e-broken.json"), "{ \"Name\": ");
        var problems = new List<string>();
        var read = Assert.Single(AbilityEdits.Load(project, problems));
        Assert.Equal(good.Identity, read.Identity);
        output.WriteLine(string.Join("\n", problems));
        Assert.Equal(5, problems.Count);
    }

    [Theory]
    [InlineData(6, "при каждой возможности")]   // what the kit wrote by itself up to 0.9.72: such a project needs no change
    [InlineData(3, "при каждой возможности")]
    [InlineData(7, "при каждой возможности")]
    [InlineData(15, "иногда")]
    [InlineData(40, "редко")]
    [InlineData(600, "редко")]
    [InlineData(0, "никогда")]
    public void How_often_the_creatures_use_it_is_one_of_four(float seconds, string title)
    {
        int k = AbilityUse.Of(seconds);
        Assert.Equal(title, AbilityUse.Choices[k].Title);
        // what is chosen anew is the same choice again
        Assert.Equal(k, AbilityUse.Of(AbilityUse.Choices[k].Seconds));
        // the module: up to eight seconds — whenever it can (COMMON_REST of eck_abilities.c)
        var a = Ready("dash");
        a.Creatures = seconds;
        Assert.Contains($" creatures {(int)(seconds * 1000)}", Encoding.Latin1.GetString(AbilityEdits.Compile([a])));
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "src", "Eck.Runtime", "eck_abilities.c")))
            root = root.Parent;
        Assert.Contains("#define COMMON_REST 8000", File.ReadAllText(Path.Combine(root!.FullName, "src", "Eck.Runtime", "eck_abilities.c")));
        Assert.Equal(k == 0, seconds is > 0 and <= 8);
    }

    [Fact]
    public void Blocks_taken_out_leave_the_course_whole()
    {
        var a = Ready("chain");
        // the target, the first block, goes: the course begins with the next one, «ещё раз» leads there too
        a.Remove(a.Nodes[0]);
        Assert.Equal((2, 2), (a.Start, a.Nodes[^1].Other));
        a.Remove(a.Nodes[1]);
        Assert.Equal(new[] { 2, 4, 5 }, a.Nodes.Select(n => n.Id));
        Assert.Equal(4, a.Nodes[0].Next);
        var made = a.Add("heal", 0, 0);
        Assert.Equal((6, false), (made.Id, made.OnTarget));
        Assert.Equal(new[] { 1, 2, 3 }, a.Nodes.Take(3).Select(n => AbilityEdits.Numbers(a)[n.Id]));
        Assert.False(AbilityEdits.Numbers(a).ContainsKey(made.Id));
    }

    [SkippableFact]
    public void The_trees_and_the_sheets_of_icons_have_a_place_for_each()
    {
        var install = RealGame.Require();
        using var game = GameData.Open(install);
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("Project"), "Деревья", install);
        project.MovesOff = KitMoves.All.Select(m => m.Key).ToList();
        var all = new List<OwnAbility>();
        OwnAbility Take(string key, PowerDomain? domain = null)
        {
            var a = Ready(key);
            a.Domain = domain ?? a.Domain;
            a.Number = AbilityEdits.NextNumber(all, a.Domain);
            AbilityEdits.Save(project, a);
            all.Add(a);
            return a;
        }
        for (int i = 0; i < 9; i++)
            Take(i % 2 == 0 ? "dash" : "aura");
        var shock = Take("bolt", PowerDomain.Energy);

        var levels = new List<BuiltLevel>();
        var problems = new List<string>();
        Assert.Equal(10, AbilityEdits.AddTo(game, project, levels, problems).Count);
        Assert.Empty(problems);
        Assert.Equal(["pwr_energy.pwr", "pwr_force.pwr", "thmfrcico1.rfi", "thmnrgico1.rfi"], levels.Select(l => l.Target.Entry).Order());
        BuiltLevel Of(string entry) => levels.Single(l => l.Target.Entry == entry);

        // nobody stands on another, everybody hangs on the root, the texts are the abilities'
        var tree = PowerTree.Parse(Of("pwr_force.pwr").Data);
        var was = PowerEdits.GameTree(game, PowerDomain.Force);
        Assert.Equal(was.Nodes.Count + 9, tree.Nodes.Count);
        Assert.DoesNotContain(tree.Problems(PowerDomain.Force), p => p.Fatal);
        foreach (var a in all.Where(a => a.Domain == PowerDomain.Force))
        {
            var node = tree.Nodes.Single(n => n.Key.Value == a.Key.Value);
            Assert.Equal((a.Name, tree.Nodes[0]), (tree.NameOf(node), Assert.Single(node.Links).Target!));
            Assert.All(tree.Nodes.Where(n => n != node), n => Assert.True(MathF.Sqrt((n.X - node.X) * (n.X - node.X) + (n.Y - node.Y) * (n.Y - node.Y)) > 33, $"{a.Name} на «{tree.NameOf(n)}»"));
        }

        // the sheet: the game's icons where they were, each new one in its cell, the same kind of texture
        var before = RfiTexture.Parse(game.Read(new AssetPath("Resource.rpk", "thmfrcico1.rfi")));
        var sheet = RfiTexture.Parse(Of("thmfrcico1.rfi").Data);
        Assert.Equal((2048, 3584, before.Format), (sheet.Width, sheet.Height, sheet.Format));
        var old = RfiTexture.FlipRows(before.DecodeRgba(), before.Width, before.Height);
        var now = RfiTexture.FlipRows(sheet.DecodeRgba(), sheet.Width, sheet.Height);
        Assert.True(now.AsSpan(0, 2048 * 1536 * 4).SequenceEqual(old.AsSpan(0, 2048 * 1536 * 4)));
        byte[] Cell(byte[] all4, int width, int number)
        {
            var cell = new byte[512 * 512 * 4];
            for (int y = 0; y < 512; y++)
                Buffer.BlockCopy(all4, (((number - 1) / 4 * 512 + y) * width + (number - 1) % 4 * 512) * 4, cell, y * 2048, 2048);
            return cell;
        }
        Assert.True(Cell(now, 2048, 18).AsSpan().SequenceEqual(AbilityEdits.PowerIcon(game, new PowerKey(0x20207))));
        // energy has one icon in the game: its sheet becomes four columns wide
        var energy = RfiTexture.Parse(Of("thmnrgico1.rfi").Data);
        Assert.Equal((2048, 2560), (energy.Width, energy.Height));
        var zap = RfiTexture.FlipRows(energy.DecodeRgba(), energy.Width, energy.Height);
        Assert.True(Cell(zap, 2048, 1).AsSpan().SequenceEqual(AbilityEdits.PowerIcon(game, new PowerKey(0x401))));
        Assert.True(Cell(zap, 2048, shock.Number).AsSpan().SequenceEqual(AbilityEdits.PowerIcon(game, new PowerKey(0x202))));
        Assert.Equal(28, AbilityEdits.GameIcons(game, 64).Count);

        // moved by the author: it stays there; another kind is still the same node; taken away it goes from the tree too
        var mine = AbilityEdits.Load(project)[1];
        var own = PowerEdits.GameTree(game, PowerDomain.Force);
        var put = AbilityEdits.Put(own, mine);
        (put.X, put.Y) = (77, -200);
        PowerEdits.SaveTree(project, PowerDomain.Force, own);
        mine.Kind = mine.Kind == AbilityKind.Lasting ? AbilityKind.Instant : AbilityKind.Lasting;
        AbilityEdits.Save(project, mine);
        var again = PowerTree.Parse(AbilityEdits.Build(game, project, AbilityEdits.Ready(AbilityEdits.Load(project)), []).Single(l => l.Target.Entry == "pwr_force.pwr").Data);
        Assert.Equal((77f, -200f, mine.Key.Value), Assert.Single(again.Nodes.Where(n => AbilityEdits.Same(n.Key.Value, mine.Identity)).Select(n => (n.X, n.Y, n.Key.Value))));
        Assert.True(AbilityEdits.Remove(project, mine));
        Assert.DoesNotContain(PowerEdits.ProjectTree(project, PowerDomain.Force)!.Nodes, n => AbilityEdits.Same(n.Key.Value, mine.Identity));

        // to another tree: another number and file, the old one gone
        var goes = AbilityEdits.Load(project).First(a => a.Domain == PowerDomain.Force);
        var file = AbilityEdits.PathOf(project, goes);
        AbilityEdits.Move(project, goes, PowerDomain.Energy);
        Assert.Equal((PowerDomain.Energy, 18), (goes.Domain, goes.Number));
        Assert.True(File.Exists(AbilityEdits.PathOf(project, goes)) && !File.Exists(file));
    }

    [SkippableFact]
    public void Sounds_are_sets_the_game_finds_by_their_names()
    {
        using var game = GameData.Open(RealGame.Require());
        var sounds = AbilitySounds.Of(game);
        Assert.All(AbilitySounds.Known, k => Assert.Contains(sounds, s => s.Set == k.Set));
        Assert.True(sounds.Count > 200, $"{sounds.Count}");
        Assert.All(sounds, s => Assert.InRange(s.Set.Length, 1, AbilitySounds.NameMax));
        Assert.NotNull(AbilitySounds.First(game, "thmfrc_blt"));
        Assert.Null(AbilitySounds.First(game, "nothing"));
    }

    [SkippableFact]
    public void A_mod_carries_abilities_by_blocks_and_a_broken_one_is_refused()
    {
        var install = RealGame.Require();
        using var game = GameData.Open(install);
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("Project"), "Способности", install);
        project.ModMoves = false;
        project.MovesOff = KitMoves.All.Select(m => m.Key).ToList();
        var dash = Ready("dash");
        // a picture of the author's for the icon: red, not square
        var red = new byte[90 * 60 * 4];
        for (int i = 0; i < red.Length; i += 4)
            (red[i], red[i + 3]) = (200, 255);
        File.WriteAllBytes(t.Sub("red.png"), Export.TextureExport.EncodePng(red, 90, 60));
        dash.Icon = AbilityEdits.TakeIcon(project, t.Sub("red.png"));
        AbilityEdits.Save(project, dash);
        AbilityEdits.Save(project, Ready("tame"));
        var bad = Ready("chain");
        (bad.Number, bad.Start) = (18, 0);
        AbilityEdits.Save(project, bad);

        var content = ModBuilder.Collect(game, project);
        Assert.Contains("Цепь ударов", Assert.Single(content.Notes));
        Assert.Equal(["Приручить", "Рывок"], content.Abilities.Select(a => a.Name));
        var file = ModBuilder.Build(game, project.Id, new ModInfo("Способности"), content, t.Sub("abilities.eckmod")).File;
        var mod = ModPackage.Open(file);
        // nothing of the game's inside: what they do, their icon by its name and the author's own picture
        Assert.Equal(ModManifest.AbilitiesFormat, mod.Manifest.Format);
        Assert.Empty(mod.Manifest.Changes);
        Assert.InRange(mod.Size, 1000, 20_000);
        Assert.StartsWith("Свои способности (2)", Assert.Single(mod.Lines));
        Assert.Contains("Свои способности (2)", ModBuilder.Readme(mod.Manifest));
        var plan = ModInstaller.Plan(game, [mod]);
        Assert.True(plan.CanInstall, string.Join("; ", plan.Problems));
        Assert.Equal(AbilityEdits.Compile(content.Abilities), AbilityEdits.Files(plan.Abilities)![AbilityEdits.ModuleFile]);
        // the player's copy gets byte for byte what the author sees at F5
        var test = new List<BuiltLevel>();
        AbilityEdits.AddTo(game, project, test, []);
        Assert.Equal(4, test.Count);
        Dictionary<string, byte[]> Built(ModPlan p) => Assert.Single(p.Overrides).BuildItems(game.Package("Resource.rpk")).ToDictionary(i => i.Name, i =>
        {
            using var ms = new MemoryStream();
            i.Data.CopyTo(ms);
            return ms.ToArray();
        });
        var made = Built(plan);
        Assert.All(test, l => Assert.True(made[l.Target.Entry].AsSpan().SequenceEqual(l.Data), l.Target.Entry));

        // another author's mod with the same number in the same tree, in a level of his a creature that has it: it gets the next number, the
        // creature follows
        var second = EckProject.Create(t.Sub("Second"), "Другой", install);
        var heavy = Ready("bolt");
        AbilityEdits.Save(second, heavy);
        second.ModMoves = false;
        Assert.Equal(dash.Identity, heavy.Identity);
        var doc = new LevelDocument(StoryStart.Level, game.Read(StoryStart.Level));
        var who = doc.Creatures.First(c => doc.CharacterOf(c) is { } r && CreatureAi.WhyNoPowers(r) == null);
        doc.SetCharacter(who, CreatureAi.WithBar(doc.CharacterOf(who)!, [0x201, heavy.Identity]));
        second.SaveLevel(StoryStart.Level, doc.Write(), 1);
        var other = ModPackage.Open(ModBuilder.Build(game, second.Id, new ModInfo("Другой"), ModBuilder.Collect(game, second), t.Sub("other.eckmod")).File);
        var both = ModInstaller.Plan(game, [mod, other]);
        Assert.True(both.CanInstall, string.Join("; ", both.Problems));
        Assert.Equal([0x111u, 0x211u, 0x212u], both.Abilities.Select(a => a.Identity).Order());
        made = Built(both);
        var tree = PowerTree.Parse(made["pwr_force.pwr"]);
        Assert.Equal(("Рывок", "Тяжёлый болт"), (tree.NameOf(tree.Nodes.Single(n => n.Key.Number == 17)), tree.NameOf(tree.Nodes.Single(n => n.Key.Number == 18))));
        var level = new LevelDocument(StoryStart.Level, made["exanima01.rfc"]);
        Assert.Equal([0x201u, 0x212u], CreatureAi.Powers(level.CharacterOf(level.Creatures[doc.Creatures.ToList().IndexOf(who)])!)!.Keys);
        // alone it keeps its number
        Assert.Equal(heavy.Identity, Assert.Single(ModInstaller.Plan(game, [other]).Abilities).Identity);

        // a manifest somebody has changed by hand: a block of an unknown kind is not taken
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Update))
        {
            var entry = zip.GetEntry(ModManifest.FileName)!;
            string text;
            using (var r = new StreamReader(entry.Open()))
                text = r.ReadToEnd();
            entry.Delete();
            using var w = new StreamWriter(zip.CreateEntry(ModManifest.FileName).Open());
            w.Write(text.Replace("\"dash\"", "\"launch\""));
        }
        Assert.Contains("способности мода", Assert.Throws<InvalidDataException>(() => ModPackage.Open(file)).Message);
    }

    [SkippableFact]
    public void The_copy_of_a_player_loads_the_module_by_itself()
    {
        var install = RealGame.Require();
        var exe = File.ReadAllBytes(Path.Combine(install.Directory, GameInstall.ExeName));
        Assert.Null(ExePatching.Check(exe, [.. GameFixes.Patches(), .. StartPoint.AsIs(false, false), .. RuntimeModule.LoadItself]));
        var (call, stub) = (RuntimeModule.LoadItself[0], RuntimeModule.LoadItself[1]);
        // .text: a place of the file is 0xC00 before its address
        static long Address(long offset) => offset + 0xC00;
        // the call of the main loop: to it before, to the stub now
        long after = Address(call.Offset) + 4;
        long loop = after + BinaryPrimitives.ReadInt32LittleEndian(call.Original);
        Assert.Equal(0xE8, exe[call.Offset - 1]);
        Assert.Equal(Address(stub.Offset), after + BinaryPrimitives.ReadInt32LittleEndian(call.Patched));
        // the stub: the name, LoadLibraryA of the import table, the jump to the main loop
        var code = stub.Patched;
        long at = Address(stub.Offset);
        long name = at + 11 + BinaryPrimitives.ReadInt32LittleEndian(code.AsSpan(7));
        Assert.Equal(RuntimeModule.FileName + "\0", Encoding.ASCII.GetString(code, (int)(name - at), RuntimeModule.FileName.Length + 1));
        Assert.Equal(ImportSlot(exe, "LoadLibraryA"), at + 17 + BinaryPrimitives.ReadInt32LittleEndian(code.AsSpan(13)));
        Assert.Equal(loop, at + 26 + BinaryPrimitives.ReadInt32LittleEndian(code.AsSpan(22)));
        // and the module is inside the kit's own library, for the installer that is one file
        var data = RuntimeModule.Data();
        Assert.NotNull(data);
        using var t = new TempDir();
        File.WriteAllBytes(t.Sub(RuntimeModule.FileName), data);
        Assert.Null(RuntimeModule.Check(t.Sub(RuntimeModule.FileName)));
    }

    /// <summary>Where the loaded exe keeps the address of an imported function (its address from the start of the image).</summary>
    private static long ImportSlot(byte[] exe, string function)
    {
        uint U32(long at) => BinaryPrimitives.ReadUInt32LittleEndian(exe.AsSpan((int)at));
        int pe = (int)U32(0x3C), sections = BitConverter.ToUInt16(exe, pe + 6), table = pe + 24 + BitConverter.ToUInt16(exe, pe + 20);
        long File(uint rva)
        {
            for (int i = 0; i < sections; i++)
                if (U32(table + i * 40 + 12) is var va && rva >= va && rva < va + U32(table + i * 40 + 16))
                    return rva - va + U32(table + i * 40 + 20);
            throw new InvalidDataException($"{rva:X}");
        }
        for (long d = File(U32(pe + 24 + 112 + 8)); U32(d + 12) != 0; d += 20)
            for (int k = 0; BitConverter.ToUInt64(exe, (int)File(U32(d + 16)) + k * 8) is var hint && hint != 0; k++)
                if (hint >> 63 == 0 && Encoding.ASCII.GetString(exe, (int)File((uint)hint) + 2, function.Length + 1) == function + "\0")
                    return U32(d + 16) + k * 8;
        throw new InvalidDataException(function);
    }

    [SkippableFact]
    public void A_creature_is_given_an_ability_as_a_power_of_the_game()
    {
        using var game = GameData.Open(RealGame.Require());
        var people = CreatureBase.Parse(LevelCreatures.BaseChunk(Formats.Rfc.RfcReader.Parse(game.Read(StoryStart.Level)))!)!;
        var record = people.Entries.Select(e => people.Record(e.Id)).First(r => r != null && CreatureAi.WhyNoPowers(r) == null)!;
        uint own = Ready("dash").Identity;
        var with = CreatureAi.WithBar(record, [0x201, own]);
        Assert.Equal([0x201, own], CreatureAi.Powers(with)!.Keys);
        Assert.Contains(CreatureAi.Powers(with)!.Entries, e => e.Key == own && e.State == NpcPowers.KnownState);
        Assert.Equal([0x201u], CreatureAi.Powers(CreatureAi.WithBar(with, [0x201]))!.Keys);
        Assert.DoesNotContain(CreatureAi.Powers(CreatureAi.WithBar(with, [0x201]))!.Entries, e => e.Key == own);
        Assert.Throws<ArgumentException>(() => { CreatureAi.WithBar(record, [0x101]); });
        Assert.Contains("своя способность", CreatureAi.PowerTitle(own));
    }
}
