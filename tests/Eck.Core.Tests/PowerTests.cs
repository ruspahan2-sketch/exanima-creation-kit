using Eck.Core.Assets;
using Eck.Core.Formats.Rpk;
using Eck.Core.Game;
using Eck.Core.Mods;
using Eck.Core.Playtest;
using Eck.Core.Powers;
using Eck.Core.Projects;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Power trees (.pwr), the exe's power tables and the project's power changes.</summary>
public sealed class PowerTests(ITestOutputHelper output)
{
    [Fact]
    public void Key_parts_read_and_write_back()
    {
        var wave = new PowerKey(0x20000204);
        Assert.Equal(4, wave.Number);
        Assert.Equal(PowerDomain.Force, wave.Domain);
        Assert.Equal(PowerBinding.Instant, wave.Binding);
        Assert.Equal(2, wave.Technique);
        Assert.Equal(0x204u, wave.Identity);
        var ward = new PowerKey(0x71020207);
        Assert.Equal(7, ward.Technique);
        Assert.True(ward.Hidden);
        Assert.Equal(1, ward.Variant);
        Assert.Equal(0x20207u, ward.Identity); // casts as Bubble: variant bit 0 is not part of the identity
        Assert.Equal(0x22000105u, PowerKey.Make(PowerDomain.Mind, 5, PowerBinding.Instant, 2, 2).Value);
        Assert.Equal(0x20000204u, new PowerKey(0x204).WithTechnique(2).Value);
        Assert.Equal(0x00020204u, wave.WithTechnique(0).WithBinding(PowerBinding.Continuous).Value);
        Assert.Equal(new PowerKey(0x22000105), new PowerKey(0x105).WithTechnique(2).WithVariant(2));
    }

    [SkippableFact]
    public void Game_trees_parse_and_write_back_byte_for_byte()
    {
        var install = RealGame.Require();
        using var game = GameData.Open(install);
        foreach (var d in PowerKey.FileDomains)
        {
            var data = game.Read(PowerEdits.Target(d));
            var tree = PowerTree.Parse(data);
            Assert.Equal(data, tree.Write());
            Assert.Equal(d, tree.Domain);
            Assert.Equal(1252, tree.TextCodePage);
            Assert.DoesNotContain(tree.Problems(d), p => p.Fatal);
            output.WriteLine($"{d}: {tree.Nodes.Count} nodes, {tree.Strings.Count} strings ({tree.Strings.Count(s => s == null)} dead), " +
                             $"root «{tree.NameOf(tree.Nodes[0])}»; warnings: {string.Join(" | ", tree.Problems(d).Select(p => p.Text))}");
        }
        var force = PowerEdits.GameTree(game, PowerDomain.Force);
        Assert.Equal(17, force.Nodes.Count);
        Assert.Equal("Blast", force.NameOf(force.Nodes[0]));
        var wave = force.Nodes.Single(n => force.NameOf(n) == "Wave");
        Assert.Same(force.Nodes[0], Assert.Single(wave.Links).Target);
        // Crush and Shield share a power in the game's own file: a warning, not an error
        Assert.Single(force.Problems(PowerDomain.Force), p => !p.Fatal && p.Text.Contains("тот же ключ"));
        Assert.Equal(23, PowerEdits.GameTree(game, PowerDomain.Mind).Nodes.Count);
        Assert.Single(PowerEdits.GameTree(game, PowerDomain.Energy).Nodes);
    }

    [SkippableFact]
    public void Russifier_trees_are_read_as_windows_1251_and_written_back()
    {
        var dir = Path.Combine(RepoRoot(), "work", "rusmod", "game");
        Skip.IfNot(File.Exists(Path.Combine(dir, "Resource.rpk")), "русификатора в work/rusmod нет — тест пропущен");
        using var archive = RpkArchive.Open(Path.Combine(dir, "Resource.rpk"));
        foreach (var d in PowerKey.FileDomains)
        {
            var data = archive.Read(archive.Find(PowerKey.FileName(d))!);
            var tree = PowerTree.Parse(data);
            Assert.Equal(1251, tree.TextCodePage);
            Assert.Equal(data, tree.Write());
            if (d == PowerDomain.Force)
            {
                Assert.Equal("Взрыв", tree.NameOf(tree.Nodes[0]));
                // a change keeps the russifier's code page
                tree.SetNodeText(tree.Nodes[0], false, "Большой взрыв");
                var again = PowerTree.Parse(tree.Write());
                Assert.Equal(1251, again.TextCodePage);
                Assert.Equal("Большой взрыв", again.NameOf(again.Nodes[0]));
                Assert.Equal("Барьер", again.NameOf(again.Nodes[1]));
            }
        }
    }

    [SkippableFact]
    public void Texts_change_without_touching_other_nodes()
    {
        var install = RealGame.Require();
        using var game = GameData.Open(install);
        var tree = PowerEdits.GameTree(game, PowerDomain.Force);
        var names = tree.Nodes.Select(tree.NameOf).ToList();
        var descriptions = tree.Nodes.Select(tree.DescriptionOf).ToList();
        var wave = tree.Nodes[2];
        tree.SetNodeText(wave, false, "Big Wave");
        tree.SetNodeText(wave, true, "Line one.\nLine two.");
        // a description shared by several nodes (the empty one at 0): the node gets its own string
        var momentum = tree.Nodes.First(n => n.DescriptionIndex == 0);
        int before = tree.Strings.Count;
        tree.SetNodeText(momentum, true, "Now it has a text.");
        Assert.Equal(before + 1, tree.Strings.Count);
        Assert.True(tree.TextChanged);
        var again = PowerTree.Parse(tree.Write());
        Assert.Equal("Big Wave", again.NameOf(again.Nodes[2]));
        Assert.Equal("Line one.\r\nLine two.", again.DescriptionOf(again.Nodes[2]));
        int m = tree.Nodes.IndexOf(momentum);
        Assert.Equal("Now it has a text.", again.DescriptionOf(again.Nodes[m]));
        for (int i = 0; i < names.Count; i++)
        {
            if (i == 2)
                continue;
            Assert.Equal(names[i], again.NameOf(again.Nodes[i]));
            if (i != m)
                Assert.Equal(descriptions[i], again.DescriptionOf(again.Nodes[i]));
        }
        Assert.DoesNotContain(again.Problems(PowerDomain.Force), p => p.Fatal);
        // Russian into the English file: plain ASCII texts let the file switch to Windows-1251 losslessly
        Assert.Null(again.CannotHold("Взрыв"));
        again.SetNodeText(again.Nodes[0], false, "Взрыв");
        var third = PowerTree.Parse(again.Write());
        Assert.Equal(1251, third.TextCodePage);
        Assert.Equal("Взрыв", third.NameOf(third.Nodes[0]));
        Assert.Equal("Big Wave", third.NameOf(third.Nodes[2]));
        // characters neither code page holds are refused
        Assert.NotNull(third.CannotHold("日本"));
        Assert.Throws<ArgumentException>(() => third.SetNodeText(third.Nodes[0], false, "日本"));
    }

    [SkippableFact]
    public void Nodes_add_link_and_remove_with_links_renumbered()
    {
        var install = RealGame.Require();
        using var game = GameData.Open(install);
        var tree = PowerEdits.GameTree(game, PowerDomain.Energy);
        var root = tree.Nodes[0];
        var weapons = new PowerNode { Key = new PowerKey(0x0002040B), NameIndex = tree.AddText("Shock Weapons"), DescriptionIndex = tree.AddText("Charge your weapon."), X = 40, Y = -50 };
        tree.Nodes.Add(weapons);
        Assert.True(tree.Link(weapons, root));
        Assert.False(tree.Link(weapons, root)); // already
        Assert.False(tree.Link(root, weapons)); // a ring
        var extra = new PowerNode { Key = PowerKey.Make(PowerDomain.Energy, 3, PowerBinding.Instant), NameIndex = tree.AddText("Spare"), DescriptionIndex = 0, X = -40, Y = -50 };
        tree.Nodes.Insert(1, extra);
        Assert.True(tree.Link(extra, root));
        Assert.DoesNotContain(tree.Problems(PowerDomain.Energy), p => p.Fatal);
        var again = PowerTree.Parse(tree.Write());
        Assert.Equal(3, again.Nodes.Count);
        Assert.Same(again.Nodes[0], again.Nodes[2].Links.Single().Target);
        Assert.Equal(1u, again.Nodes[2].Links.Single().RawTarget);
        // removing the middle node renumbers the links of the last one
        again.Remove(again.Nodes[1]);
        var third = PowerTree.Parse(again.Write());
        Assert.Equal(2, third.Nodes.Count);
        Assert.Equal("Shock Weapons", third.NameOf(third.Nodes[1]));
        Assert.Same(third.Nodes[0], third.Nodes[1].Links.Single().Target);
        Assert.Throws<InvalidOperationException>(() => third.Remove(third.Nodes[0]));
    }

    [SkippableFact]
    public void Lines_turn_go_over_to_other_nodes_and_branches_are_found()
    {
        var install = RealGame.Require();
        using var game = GameData.Open(install);
        var tree = PowerEdits.GameTree(game, PowerDomain.Force);
        var root = tree.Nodes[0];
        // the whole tree of force grows from its root; a leaf is a branch of one
        Assert.Equal(17, tree.Branch(root).Count);
        var leaf = tree.Nodes.First(n => !tree.Dependents(n).Any());
        Assert.Equal([leaf], tree.Branch(leaf));

        // the end at the needed node goes over: straight then, the order of the requirements stays
        var node = tree.Nodes.First(n => n.Links.Count == 1 && n.Links[0].Target is { } t && t != root && !tree.Branch(n).Contains(t));
        var link = node.Links[0];
        var old = link.Target!;
        Assert.Null(tree.CannotMoveEnd(node, link, true, root));
        Assert.True(tree.MoveEnd(node, link, true, root));
        Assert.Same(root, link.Target);
        Assert.True(PowerTree.IsStraight(node, link));
        Assert.DoesNotContain(node, tree.Dependents(old));
        // the angle is the game's: straight up is half a turn (y grows down)
        Assert.Equal(0.5f, MathF.Abs(PowerTree.Turn(0, -10)), 4);
        Assert.Equal(0.25f, PowerTree.Turn(10, 0), 4);

        // the other end: the line is another node's then
        var other = tree.Nodes.First(n => n != root && n != node && n.Links.All(l => l.Target != root) && !tree.Needs(root, n));
        int had = other.Links.Count;
        Assert.True(tree.MoveEnd(node, link, false, other));
        Assert.Empty(node.Links);
        Assert.Equal(had + 1, other.Links.Count);
        Assert.Same(link, other.Links[^1]);

        // what cannot be: itself, the root needing something, twice the same, a ring
        Assert.NotNull(tree.CannotMoveEnd(other, link, true, other));
        Assert.Contains("корня", tree.CannotLink(root, node));
        Assert.Contains("уже есть", tree.CannotLink(other, root));
        var grown = tree.Nodes.First(n => n != root && tree.Dependents(n).Any());
        var child = tree.Dependents(grown).First();
        Assert.Contains("получился бы круг", tree.CannotLink(grown, child));
        Assert.False(tree.MoveEnd(other, link, false, root));

        // a line turned by hand is kept to the last bit, and is not straight any more
        link.CurveA += 0.1f;
        Assert.False(PowerTree.IsStraight(other, link));
        var again = PowerTree.Parse(tree.Write());
        Assert.Equal(link.CurveA, again.Nodes[tree.Nodes.IndexOf(other)].Links[^1].CurveA);
        PowerTree.Straighten(other, link);
        Assert.True(PowerTree.IsStraight(other, link));
    }

    [SkippableFact]
    public void Problems_find_what_would_crash_the_game()
    {
        var install = RealGame.Require();
        using var game = GameData.Open(install);
        var tree = PowerEdits.GameTree(game, PowerDomain.Force);
        tree.Nodes[1].NameIndex = 5000;
        tree.Nodes[2].Key = new PowerKey(tree.Nodes[2].Key.Value & 0xFFFF00FF | 0x0100); // mind byte in the force file
        tree.Nodes[3].Key = new PowerKey(tree.Nodes[3].Key.Value | 0x100000); // the runtime bar bit
        tree.Nodes[4].Links.Add(new PowerLink { RawTarget = 99 });
        tree.Nodes[0].Links.Add(new PowerLink { Target = tree.Nodes[5] });
        var fatal = tree.Problems(PowerDomain.Force).Where(p => p.Fatal).Select(p => p.Text).ToList();
        output.WriteLine(string.Join("\n", fatal));
        Assert.Contains(fatal, t => t.Contains("строку 5000"));
        Assert.Contains(fatal, t => t.Contains("домен в ключе 1"));
        Assert.Contains(fatal, t => t.Contains("лишние биты"));
        Assert.Contains(fatal, t => t.Contains("узел 99"));
        Assert.Contains(fatal, t => t.Contains("корня"));
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("p"), "Силы", install);
        Assert.Throws<InvalidDataException>(() => PowerEdits.SaveTree(project, PowerDomain.Force, tree));
        Assert.Empty(PowerEdits.ChangedTrees(project));
    }

    [SkippableFact]
    public void Exe_costs_match_the_catalog_and_patch_only_a_test_copy()
    {
        var install = RealGame.Require();
        var exe = File.ReadAllBytes(Path.Combine(install.Directory, GameInstall.ExeName));
        var costs = PowerCatalog.ReadCosts(exe);
        Assert.NotNull(costs);
        foreach (var p in PowerCatalog.All)
            Assert.Equal(p.Cost, costs![p.Identity]);
        Assert.Equal(33, PowerCatalog.All.Count);
        Assert.Equal(PowerCatalog.All.Count, PowerCatalog.All.Select(p => p.Identity).Distinct().Count());
        // still known after the quick start changed it
        var quick = (byte[])exe.Clone();
        foreach (var q in QuickStart.Patches)
            q.Patched.CopyTo(quick, q.Offset);
        Assert.True(PowerCatalog.IsKnownBuild(quick));
        var other = (byte[])exe.Clone();
        other[0x1000] ^= 0xFF;
        Assert.False(PowerCatalog.IsKnownBuild(other));
        Assert.Null(PowerCatalog.ReadCosts(other));

        var edits = new PowerCosts();
        Assert.True(edits.Set(0x201, 0.05f));
        Assert.False(edits.Set(0x201, 0.05f));
        Assert.True(edits.Set(0x604, 0.5f));
        Assert.Throws<ArgumentOutOfRangeException>(() => edits.Set(0x202, 1.5f));
        Assert.Throws<ArgumentException>(() => edits.Set(0x299, 0.1f));
        var patches = edits.Patches();
        Assert.Equal(2, patches.Count);
        Assert.Null(ExePatching.Check(quick, patches));
        using var t = new TempDir();
        var copyExe = t.Sub(GameInstall.ExeName);
        File.WriteAllBytes(copyExe, quick);
        Assert.NotNull(ExePatching.Apply(copyExe, patches)); // no playtest marker: not a test copy
        File.WriteAllText(t.Sub(PlaytestBuilder.MarkerFile), "test");
        Assert.Null(ExePatching.Apply(copyExe, patches));
        var after = PowerCatalog.ReadCosts(File.ReadAllBytes(copyExe))!;
        Assert.Equal(0.05f, after[0x201]);
        Assert.Equal(0.5f, after[0x604]);
        Assert.Equal(0.10f, after[0x202]);
        var written = File.ReadAllBytes(copyExe);
        int changed = Enumerable.Range(0, exe.Length).Count(i => quick[i] != written[i]);
        Assert.InRange(changed, 2, 8);
        // a second time is harmless (the bytes are already the new ones)
        Assert.Null(ExePatching.Apply(copyExe, patches));
        // back to the game's own cost: removed from the project
        Assert.True(edits.Set(0x201, 0.10f));
        Assert.Single(edits.Costs);
        Assert.Equal(File.ReadAllBytes(Path.Combine(install.Directory, GameInstall.ExeName)), exe);
    }

    [SkippableFact]
    public void Project_tree_goes_into_a_mod_and_comes_back_from_the_players_game()
    {
        var install = RealGame.Require();
        using var game = GameData.Open(install);
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("Project"), "Силы в моде", install);
        var tree = PowerEdits.GameTree(game, PowerDomain.Force);
        tree.Nodes[2].X += 40;
        tree.SetNodeText(tree.Nodes[2], false, "Big Wave");
        tree.Nodes[2].Key = tree.Nodes[2].Key.WithTechnique(0);
        PowerEdits.SaveTree(project, PowerDomain.Force, tree);
        Assert.Equal([PowerDomain.Force], PowerEdits.ChangedTrees(project));
        var saved = PowerEdits.ProjectTree(project, PowerDomain.Force)!;
        Assert.Equal("Big Wave", saved.NameOf(saved.Nodes[2]));
        var costs = new PowerCosts();
        costs.Set(0x201, 0.2f);
        PowerEdits.SaveCosts(project, costs);
        Assert.Single(PowerEdits.BuildCosts(project));

        var content = ModBuilder.Collect(game, project);
        Assert.Empty(content.Notes);
        Assert.Equal(0.2f, content.Numbers!.Powers!.Get(0x201));       // the costs go too since 0.9.51
        var built = ModBuilder.Build(game, project.Id, new ModInfo("Силы"), content, t.Sub("powers.eckmod"));
        var mod = ModPackage.Open(built.File);
        var change = Assert.Single(mod.Manifest.Changes);
        Assert.Equal(ModChangeKind.Patch, change.Kind);
        Assert.Equal("pwr_force.pwr", change.Entry);
        Assert.StartsWith("Дерево сил «Сила»", change.Title);
        var plan = ModInstaller.Plan(game, [mod]);
        Assert.True(plan.CanInstall, string.Join("; ", plan.Problems));
        using var archive = RpkArchive.Open(Path.Combine(install.Directory, "Resource.rpk"));
        var made = Assert.Single(plan.Overrides).BuildItems(archive).Single(i => i.Name == "pwr_force.pwr");
        using var ms = new MemoryStream();
        made.Data.CopyTo(ms);
        Assert.Equal(tree.Write(), ms.ToArray());

        Assert.True(PowerEdits.RemoveTree(project, PowerDomain.Force));
        Assert.Empty(PowerEdits.BuildTrees(project));
        Assert.True(Directory.GetFiles(project.BackupDirectory, "pwr_force.pwr.*.removed.bak").Length == 1);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "EXANIMA CREATION KIT.txt")))
            dir = dir.Parent;
        return dir?.FullName ?? AppContext.BaseDirectory;
    }
}
