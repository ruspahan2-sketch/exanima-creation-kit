using Eck.Core.Assets;
using Eck.Core.Levels;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>The user's own groups of a level's objects (0.9.28): nesting, dissolving, the project's file.</summary>
public sealed class SceneGroupsTests(ITestOutputHelper output)
{
    [Fact]
    public void Names_are_cleaned_and_kept_unique_nesting_refuses_a_loop_and_dissolving_moves_up()
    {
        var g = new SceneGroups();
        object a = new(), b = new(), c = new();
        Assert.Equal("Оружие и щиты", SceneGroups.CleanName("  Оружие   и\tщиты "));
        Assert.Equal(SceneGroups.MaxName, SceneGroups.CleanName(new string('я', 100)).Length);
        var weapons = g.Create("Оружие", [a, b]);
        var first = g.Create(null, []);
        var second = g.Create("", []);
        Assert.Equal("Группа 1", first.Name);
        Assert.Equal("Группа 2", second.Name);
        Assert.Equal("оружие 2", g.Create("оружие", []).Name);
        Assert.Throws<ArgumentException>(() => g.Rename(first, "ОРУЖИЕ"));
        Assert.Throws<ArgumentException>(() => g.Rename(first, "   "));
        g.Rename(first, "Мечи");

        // a record is in one group: adding it elsewhere moves it
        g.Nest(first, weapons);
        Assert.Equal(2, g.Add(first, [b, c]));
        Assert.Same(first, g.GroupOf(b));
        Assert.Equal([a], weapons.Members);
        Assert.Equal("Оружие / Мечи", first.Path);
        Assert.Equal([a, b, c], g.MembersDeep(weapons));
        Assert.Equal(["Оружие", "Мечи", "Группа 2", "оружие 2"], g.All.Select(x => x.Name));
        Assert.Throws<ArgumentException>(() => g.Nest(weapons, first));
        Assert.Throws<ArgumentException>(() => g.Nest(weapons, weapons));

        // hidden with its group
        g.SetHidden(weapons, true);
        Assert.True(g.IsHidden(c));
        Assert.True(first.HiddenInView);
        Assert.False(first.Hidden);

        // dissolving «Мечи»: its objects go to «Оружие»; dissolving «Оружие»: back to none, the inner groups move up
        var inner = g.Create("Короткие", [c], first);
        g.Dissolve(first);
        Assert.Same(weapons, g.GroupOf(b));
        Assert.Same(weapons, inner.Parent);
        g.Dissolve(weapons);
        Assert.Null(g.GroupOf(a));
        Assert.Null(inner.Parent);
        Assert.Same(inner, g.GroupOf(c));
        Assert.Equal(1, g.Remove([a, b, c]));
        Assert.Throws<ArgumentException>(() => g.Add(weapons, [a]));
    }

    [SkippableFact]
    public void The_groups_come_back_from_the_project_file_even_after_objects_before_them_were_removed()
    {
        using var game = GameData.Open(RealGame.Require());
        var data = game.Read(StoryStart.Level);
        var doc = new LevelDocument(StoryStart.Level, data);
        var instances = doc.Instances.ToList();
        var placements = doc.Placements.ToList();
        Assert.True(instances.Count > 20 && placements.Count > 20);
        var lights = doc.Lights;
        var groups = new SceneGroups();
        var items = groups.Create("Предметы у входа", [instances[10], instances[11], instances[^1]]);
        var decor = groups.Create("Обстановка", [placements[5], placements[^2]], items);
        if (lights.Count > 0)
            groups.Add(decor, [lights[0]]);
        if (doc.Creatures.Count > 0)
            groups.Add(items, [doc.Creatures[0]]);
        groups.SetHidden(decor, true);
        groups.Create("Пустая", []);

        using var t = new TempDir();
        var dir = t.Sub("scenegroups");
        var path = Path.Combine(dir, SceneGroups.FileOf(doc.Source));
        groups.Save(path, doc);
        output.WriteLine($"{SceneGroups.FileOf(doc.Source)}: {new FileInfo(path).Length} байт");
        Assert.Equal("levels/Resource.rpk_exanima01.rfc.groups.json", SceneGroups.FileOf(new AssetPath("Resource.rpk", "exanima01.rfc")));

        // the same level read anew: every member found at its place
        var again = new LevelDocument(StoryStart.Level, data);
        var read = SceneGroups.Load(path, again, out int lost);
        Assert.Equal(0, lost);
        Assert.Equal(groups.All.Select(g => (g.Path, g.Hidden, g.Members.Count)), read.All.Select(g => (g.Path, g.Hidden, g.Members.Count)));
        var readItems = read.Find("Предметы у входа")!;
        Assert.Same(again.Instances[10], readItems.Members[0]);
        Assert.Same(again.Instances[^1], readItems.Members[2]);
        Assert.True(read.IsHidden(again.Placements.ElementAt(5)));

        // objects before the grouped ones removed (the numbers shift) and one grouped removed: the others are found
        var shifted = new LevelDocument(StoryStart.Level, data);
        var keep10 = shifted.Instances[10];
        var keepLast = shifted.Instances[^1];
        shifted.Remove(shifted.Instances[2]);
        shifted.Remove(shifted.Instances[3]);
        shifted.Remove(shifted.Instances[9]); // was the 12th (number 11): «Предметы у входа»'s second
        var moved = SceneGroups.Load(path, shifted, out lost);
        Assert.Equal(1, lost);
        var movedItems = moved.Find("Предметы у входа")!;
        Assert.Same(keep10, movedItems.Members[0]);
        Assert.Same(keepLast, movedItems.Members[1]);
        Assert.Equal(8, shifted.IndexOf(keep10));
        // written again: by the new numbers
        moved.Save(path, shifted);
        Assert.Equal(0, SceneGroups.Load(path, shifted, out lost).Count - moved.Count);
        Assert.Equal(0, lost);

        // a file broken by hand: a loop of parents stays at the top, no group is lost
        File.WriteAllText(path, """
            { "version": 1, "level": "x", "groups": [
              { "name": "А", "parent": "Б", "members": [] },
              { "name": "Б", "parent": "А", "members": [ { "kind": "object", "index": 99999, "what": "?", "at": [0, 0, 0] } ] },
              { "name": "  ", "members": [] } ] }
            """);
        var broken = SceneGroups.Load(path, shifted, out lost);
        Assert.Equal(1, lost);
        Assert.Equal(3, broken.Count);
        Assert.Contains(broken.All, g => g.Parent == null);
        Assert.Equal("Группа 1", broken.All.Last().Name);

        // no file: no groups
        Assert.Equal(0, SceneGroups.Load(Path.Combine(dir, "нет.json"), shifted, out lost).Count);
    }
}
