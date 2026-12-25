using System.Text;
using Eck.Core.Ai;
using Eck.Core.Assets;
using Eck.Core.Game;
using Eck.Core.Levels;
using Eck.Core.Mods;
using Eck.Core.Playtest;
using Eck.Core.Projects;
using Eck.Core.Talk;


namespace Eck.Core.Tests;

/// <summary>Who a creature is to the player (0.9.55): foe, neutral, ally, companion; the file by which another's body is taken.</summary>
public class PlayerTieTests
{
    private static LevelDocument Room(GameData game) =>
        new(StartRoomLevel.ProjectSource, StartRoomLevel.EditableFile(game, LevelObjects.Globals.Load(game)));

    [SkippableFact]
    public void The_four_ties_make_two_sides_and_those_on_none()
    {
        using var game = GameData.Open(RealGame.Require());
        var roles = TalkEdits.Roles(game, null);
        foreach (var k in PlayerTies.All)
        {
            var role = PlayerTies.ToRole(k);
            var back = RoleRecord.Read(role.Write(TalkEdits.Encode), Encoding.Latin1);
            Assert.Equal(5, back.Entries.Count);
            Assert.Equal(CharacterRoles.PlayerRole, back.Entries[0].Target);
            // the game's own words of a companion, once: those who have them are not asked again
            Assert.Equal(k.Tie == PlayerTie.Companion, back.Entries[0].Meet?.Contains("Actor[0].HasRole($1F)") == true && back.Entries[0].Meet!.Contains("Activity = 4"));
        }
        Assert.Equal(-100, PlayerTies.Thinks(PlayerTie.Ally, PlayerTie.Enemy));
        Assert.Equal(100, PlayerTies.Thinks(PlayerTie.Companion, PlayerTie.Ally));
        Assert.True(PlayerTies.Thinks(PlayerTie.Enemy, PlayerTie.Enemy) > 0);
        Assert.Equal(0, PlayerTies.Thinks(PlayerTie.Neutral, PlayerTie.Enemy));

        var doc = Room(game);
        var people = LevelCreatures.BaseNames(LevelCreatures.BaseChunk(doc.File).AsSpan(8)).ToList();
        byte[] villager = doc.CreatureBase!.Record(41)!, zombie = doc.CreatureBase.Record(people.First(p => p.Name == "Zombie01").Id)!;
        AiJudgement Of(byte[] r) => AiRules.Judge(roles, CharacterRecord.Roles(r)!, CreatureAi.Traits(r)!.Value);

        // one of the people of the story and a zombie become foes that attack at sight, whatever they were
        foreach (var who in new[] { villager, zombie })
            Assert.Equal(AiVerdict.Attacks, Of(PlayerTies.Give(roles, who, PlayerTie.Enemy)).Verdict);
        var calm = PlayerTies.Give(roles, zombie, PlayerTie.Neutral);
        Assert.Equal(AiVerdict.NotHostile, Of(calm).Verdict);
        Assert.Equal(CreatureAi.Traits(zombie), CreatureAi.Traits(calm));

        // a zombie that is a friend is on the side of people, its first role decides; a foe again — of the dead again
        var friend = PlayerTies.Give(roles, zombie, PlayerTie.Companion);
        var list = CharacterRecord.Roles(friend)!;
        Assert.Equal(PlayerTies.Find(PlayerTie.Companion)!.Id, list[0].Id);
        Assert.Equal(CharacterRoles.HumanRole, CharacterRoles.FactionOf(list));
        Assert.Equal(100, roles.Attitude(list, roles.PlayerRoles).Disposition);
        var foe = CharacterRecord.Roles(PlayerTies.Give(roles, friend, PlayerTie.Enemy))!;
        Assert.Equal(PlayerTie.Enemy, PlayerTies.Of(foe));
        Assert.Equal(8u, CharacterRoles.FactionOf(foe));
        Assert.Single(foe, e => PlayerTies.Find(e.Id) != null);
        Assert.Equal(PlayerTie.Enemy, PlayerTies.Natural(roles, CharacterRecord.Roles(zombie)!));
        Assert.Equal(PlayerTie.None, PlayerTies.Of(CharacterRecord.Roles(PlayerTies.Give(roles, friend, PlayerTie.None))));
    }

    [SkippableFact]
    public void Copies_and_mods_get_the_roles_when_somebody_has_them()
    {
        using var game = GameData.Open(RealGame.Require());
        using var temp = new TempDir();
        var project = EckProject.Create(temp.Sub("project"), "Ties", game.Install);
        var doc = Room(game);
        var plain = new BuiltLevel("room", StoryStart.Level, doc.Write(), 1);
        Assert.Empty(TalkEdits.Build(game, project, null, [plain]));
        var zombie = doc.AddCreature(1, StoryStart.Player, 0, "zombie");
        doc.SetCharacter(zombie, PlayerTies.Give(TalkEdits.Roles(game, project), doc.CharacterOf(zombie)!, PlayerTie.Ally), "ally");
        project.SaveLevel(StartRoomLevel.ProjectSource, doc.Write(), 1);
        var made = Assert.Single(TalkEdits.Build(game, project, null, [new BuiltLevel("room", StoryStart.Level, doc.Write(), 1)]));
        Assert.Equal(CharacterRoles.File, made.Target);
        var inGame = CharacterRoles.Parse(made.Data);
        Assert.All(PlayerTies.All, k => Assert.Equal(5, inGame.Role(k.Id)!.Relations.Count));
        Assert.Equal(CharacterRoles.Load(game).All.Count + 4, inGame.All.Count);
        Assert.Contains(ModBuilder.Collect(game, project, startRoom: true).Levels, l => l.Target.Equals(CharacterRoles.File));
    }

    [SkippableFact]
    public void The_file_of_bodies_says_the_keys_and_the_races_in_the_letters_of_the_game()
    {
        using var game = GameData.Open(RealGame.Require());
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var text = Encoding.GetEncoding(1251).GetString(PlayFile.Write(game, new PlayOptions(As: 0x8000002D)));
        Assert.StartsWith("eck-play 1\nbody 66\nbars 1 72\nhud 1\ntalk 1\nas 8000002d locale 2\n", text);
        Assert.Contains("\nrace 4 Огр\n", text);
        Assert.Equal(18, text.Split('\n').Count(l => l.StartsWith("race ")));
        Assert.DoesNotContain("?", text);
        var other = new Dictionary<string, byte[]> { ["eck_abilities.txt"] = [1] };
        Assert.Same(other, PlayFile.With(other, game, null));
        Assert.Same(other, PlayFile.With(other, game, new PlayOptions(false, false, Talk: false)));
        Assert.Equal(2, PlayFile.With(other, game, new PlayOptions())!.Count);
        Assert.Contains("body 0", Encoding.ASCII.GetString(PlayFile.Write(game, new PlayOptions(Bodies: false))));
        // slow motion is asked for by itself (0.9.58): a mod of players' has none of it
        Assert.DoesNotContain("time ", text);
        var slow = Encoding.GetEncoding(1251).GetString(PlayFile.Write(game, new PlayOptions(Time: true)));
        Assert.Contains("\ntime 78 77\n", slow);
        Assert.Contains("say pace4 Время стоит", slow);
        Assert.Contains("N: замедлить время", slow);
        // saving by a key (0.9.68), told among the other keys
        Assert.DoesNotContain("save ", slow);
        var saves = Encoding.GetEncoding(1251).GetString(PlayFile.Write(game, new PlayOptions(Bodies: false, Bars: false, Talk: false, Save: true)));
        Assert.Contains("\nsave 116 120\n", saves);
        Assert.Contains("\nsay hint F5: сохранить    F9: вернуться\nen say hint F5: save    F9: go back\n", saves);
    }

    [SkippableFact]
    public void A_mod_may_have_the_bars_and_two_mods_may_have_foes()
    {
        var install = RealGame.Require();
        using var game = GameData.Open(install);
        using var t = new TempDir();
        ModPackage Mod(string name, bool bars, PlayerTie tie, AssetPath level)
        {
            var project = EckProject.Create(t.Sub(name), name, install);
            var doc = new LevelDocument(level, game.Read(level));
            var who = doc.Creatures.First(c => doc.CharacterOf(c) is { } r && CharacterRecord.Roles(r) != null && !c.HasPose);
            doc.SetCharacter(who, PlayerTies.Give(TalkEdits.Roles(game, project), doc.CharacterOf(who)!, tie), "tie");
            project.SaveLevel(level, doc.Write(), 1);
            project.ModBars = bars;
            project.ModMoves = false;
            project.Save();
            Assert.Equal(bars, EckProject.Load(project.Directory).ModBars);
            var made = ModBuilder.Build(game, name, new ModInfo(name), ModBuilder.Collect(game, project), t.Sub(name + ".eckmod"));
            Assert.Equal(bars ? ModManifest.BarsFormat : ModManifest.BaseFormat, made.Manifest.Format);
            Assert.Equal(bars, made.Manifest.Lines.Any(l => l.StartsWith("Полоски здоровья")));
            return ModPackage.Open(made.File);
        }
        var first = Mod("first", bars: true, PlayerTie.Enemy, StoryStart.Level);
        var second = Mod("second", bars: false, PlayerTie.Companion, new AssetPath("Resource.rpk", "exanima03.rfc"));
        // both bring the same four roles: no quarrel about the file of roles
        var plan = ModInstaller.Plan(game, [first, second]);
        Assert.Empty(plan.Problems);
        Skip.IfNot(Path.GetPathRoot(t.Sub("Copy")) is { Length: > 0 });
        var copy = ModInstaller.Install(game, [first, second], t.Sub("Copy")).Directory;
        var file = Encoding.ASCII.GetString(File.ReadAllBytes(Path.Combine(copy, PlayFile.FileName)));
        // (the views are there for whoever puts their mod beside these; no Russian letters in this copy, and no word of the keys of the kit's test copy)
        Assert.StartsWith("eck-play 1\nbody 0\nbars 1 72\nhud 1\ntalk 0\nviews 71 0\nsay view0 The game's view", file);
        Assert.Contains("\nrace 1 Human\n", file);
        Assert.DoesNotContain("say hint", file);
        Assert.DoesNotContain("en say ", file);
        Assert.True(File.Exists(Path.Combine(copy, RuntimeModule.FileName)));
        using var made2 = GameData.Open(GameInstall.TryOpen(copy, out _)!);
        Assert.True(CharacterRoles.Load(made2).Has(PlayerTies.FirstId + 3));
    }
}
