using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Eck.Core.Assets;
using Eck.Core.Playtest;
using Eck.Core.Projects;
using Xunit;

namespace Eck.Core.Tests;

/// <summary>The views from behind the shoulder and out of the eyes (0.9.72, the user's point 64): what the kit tells the module of them, and that the module knows the game it is made for.</summary>
public class PlayViewTests
{
    private static string Source(string name)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "src", "Eck.Runtime", name)))
            root = root.Parent;
        Assert.NotNull(root);
        return File.ReadAllText(Path.Combine(root!.FullName, "src", "Eck.Runtime", name));
    }

    [SkippableFact]
    public void The_file_says_the_key_the_first_view_and_the_words_in_both_languages()
    {
        using var game = GameData.Open(RealGame.Require());
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        string Text(PlayOptions o) => Encoding.GetEncoding(1251).GetString(PlayFile.Write(game, o));
        // asked for by itself: nothing else is there, and nothing of it without it
        var alone = Text(new PlayOptions(Bodies: false, Bars: false, Talk: false, View: true));
        Assert.Contains("\nview 71 0\n", alone);
        Assert.Contains("\nsay hint G: вид\nen say hint G: view\n", alone);
        Assert.DoesNotContain("\nview ", Text(new PlayOptions(Time: true, Save: true, BarsKey: true)));
        Assert.True(new PlayOptions(Bodies: false, Bars: false, Talk: false, View: true).Any);
        Assert.False(new PlayOptions(Bodies: false, Bars: false, Talk: false, First: PlayView.Eyes).Any);
        // which one the level begins with; a word for each of the three, for either language, in letters the game's font has
        var eyes = Text(new PlayOptions(View: true, First: PlayView.Eyes));
        Assert.Contains("\nview 71 2\n", eyes);
        Assert.Contains("\nview 71 1\n", Text(new PlayOptions(View: true, First: PlayView.Behind)));
        foreach (var view in Enum.GetValues<PlayView>())
        {
            Assert.Single(Regex.Matches(eyes, $"^say view{(int)view} \\S.*G: ", RegexOptions.Multiline));
            Assert.Single(Regex.Matches(eyes, $"^en say view{(int)view} [ -~]*G: [ -~]*$", RegexOptions.Multiline));
        }
        Assert.DoesNotContain("?", eyes);
        Assert.Contains("H: полоски здоровья    G: вид", eyes);
        // the pointer by the middle button of the mouse (point 74): said by both views of the kit's, not by the game's own, where the button turns the camera; at once when a level begins with one of them
        Assert.Equal(["1", "2"], Regex.Matches(eyes, "^say view(.) .*Средняя кнопка мыши: курсор$", RegexOptions.Multiline).Select(m => m.Groups[1].Value));
        Assert.Equal(["1", "2"], Regex.Matches(eyes, "^en say view(.) .*Middle mouse button: pointer$", RegexOptions.Multiline).Select(m => m.Groups[1].Value));
        Assert.Contains("G: вид    Средняя кнопка мыши: курсор", eyes);
        Assert.DoesNotContain("G: вид    Средняя", alone);
    }

    [Fact]
    public void The_module_counts_the_views_and_names_their_words_as_the_kit_does()
    {
        Assert.Matches(@"enum \{ VIEW_GAME, VIEW_BEHIND, VIEW_EYES, VIEWS \};", Source("eck_camera.h"));
        Assert.Equal([PlayView.Game, PlayView.Behind, PlayView.Eyes], Enum.GetValues<PlayView>());
        var play = Source("eck_play.c");
        Assert.Contains("\"view0\", \"view1\", \"view2\", \"moves\", \"item0\", \"item1\", \"item2\", \"views\"}", play);
        Assert.Contains("\"view %d %d\", &g_key_view, &g_view_first", play);
        // in a player's copy they are a mod: the module knows it by the name the kit gives it (point 85)
        Assert.Contains("\"views %d %d\", &g_key_view, &g_view_first", play);
        Assert.Contains($"ModsFeature(\"{Mods.KitMods.Views}\")", play);
        Assert.Contains($"ModsFeature(\"{Mods.KitMods.Network}\")", Source("eck_net.c"));
        Assert.Contains($"ModsFeature(\"{Mods.KitMods.Saves}\")", Source("eck_slots.c"));
        foreach (var feature in new[] { Mods.KitMods.Network, Mods.KitMods.Saves })
            Assert.Contains($"ModsWatch(\"{feature}\"", Source("eck_menu.c"));
        // the middle button is taken where the game itself is told of the buttons, and what is small and far is left out of the level alone: the bag's things lie in scenes of their own
        var camera = Source("eck_camera.c");
        Assert.Contains("PTRAT(GAME(BUTTON_TOLD), 0) = (BYTE *)OnButton;", camera);
        Assert.Contains("if (!scene || scene != PTRAT(view, SCENE_SEEN))", Source("eck_open.c"));
        // no key of the kit's twice, none of those the game turns its own camera by
        int[] keys = [PlayFile.BodyKey, PlayFile.BarsKey, PlayFile.SlowerKey, PlayFile.UsualKey, PlayFile.ViewKey, PlayFile.SaveKey, PlayFile.LoadKey];
        Assert.Equal(keys.Length, keys.Distinct().Count());
        Assert.DoesNotContain((int)'V', keys);
    }

    [Fact]
    public void The_choice_is_kept_with_the_settings_of_the_kit()
    {
        var plain = new KitSettings();
        Assert.True(plain.PlaytestView);
        Assert.Equal(PlayView.Game, plain.PlaytestViewFirst);
        using var t = new TempDir();
        var path = t.Sub("settings.json");
        EckJson.Save(path, new KitSettings { PlaytestView = false, PlaytestViewFirst = PlayView.Eyes }, null);
        var back = EckJson.Load<KitSettings>(path);
        Assert.False(back.PlaytestView);
        Assert.Equal(PlayView.Eyes, back.PlaytestViewFirst);
        // a file of an older kit does not know of it
        File.WriteAllText(path, "{ \"PlaytestBodies\": true }");
        Assert.True(EckJson.Load<KitSettings>(path).PlaytestView);
    }

    /// <summary>Every place of the game's code the module compares before it does anything is there in the game of the user: else the views would be off, and nobody would know why.</summary>
    [SkippableFact]
    public void Every_place_of_the_game_the_module_asks_for_is_there()
    {
        var install = RealGame.Require();
        Skip.IfNot(install.Version.IsKnown);
        var exe = File.ReadAllBytes(Path.Combine(install.Directory, "Exanima.exe"));
        int pe = BinaryPrimitives.ReadInt32LittleEndian(exe.AsSpan(0x3C)), count = BinaryPrimitives.ReadUInt16LittleEndian(exe.AsSpan(pe + 6)), first = pe + 24 + BinaryPrimitives.ReadUInt16LittleEndian(exe.AsSpan(pe + 20));
        int At(int rva)
        {
            for (int i = 0; i < count; i++)
            {
                int o = first + i * 40, size = BinaryPrimitives.ReadInt32LittleEndian(exe.AsSpan(o + 8)), va = BinaryPrimitives.ReadInt32LittleEndian(exe.AsSpan(o + 12)), raw = BinaryPrimitives.ReadInt32LittleEndian(exe.AsSpan(o + 20));
                if (rva >= va && rva < va + size)
                    return raw + rva - va;
            }
            return -1;
        }
        var places = Regex.Matches(Source("eck_camera.c"), "\\{\"(\\w+)\", 0x([0-9A-F]+), (\\d+), \"([0-9A-F? ]+)\"\\}");
        Assert.True(places.Count >= 20, $"{places.Count}");
        foreach (Match p in places)
        {
            int rva = int.Parse(p.Groups[2].Value, NumberStyles.HexNumber), at = At(rva);
            var bytes = p.Groups[4].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(int.Parse(p.Groups[3].Value), bytes.Length);
            Assert.True(at > 0, p.Groups[1].Value);
            for (int i = 0; i < bytes.Length; i++)
                Assert.True(bytes[i] == "??" || exe[at + i] == byte.Parse(bytes[i], NumberStyles.HexNumber), $"{p.Groups[1].Value} {rva:X}+{i}: {exe[at + i]:X2}, not {bytes[i]}");
        }
        // what is led away begins with whole instructions, five bytes or more, and lies where eight bytes can be changed at once
        var led = Regex.Matches(Source("eck_camera.c"), "Detour\\(0x([0-9A-F]+), (\\d+),");
        Assert.True(led.Count >= 15);
        var known = places.Select(p => p.Groups[2].Value).ToHashSet();
        foreach (Match d in led)
        {
            Assert.Contains(d.Groups[1].Value, known);
            Assert.Equal(0, int.Parse(d.Groups[1].Value, NumberStyles.HexNumber) & 7);
            Assert.InRange(int.Parse(d.Groups[2].Value), 5, 32);
        }
    }
}
