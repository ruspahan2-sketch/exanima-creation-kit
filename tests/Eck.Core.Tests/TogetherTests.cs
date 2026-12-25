using System.Text;
using Eck.Core.Assets;
using Eck.Core.Levels;
using Eck.Core.Playtest;

namespace Eck.Core.Tests;

/// <summary>«Играть вместе» (0.9.66): the file the module of the game reads, addresses, the number both must have the same, the second game on one computer.</summary>
public sealed class TogetherTests
{
    private static string[] Lines(TogetherOptions o, uint content = 0x1234ABCD) => Encoding.GetEncoding(1251).GetString(TogetherFile.Write(o, content)).Split('\n');

    static TogetherTests() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    [Fact]
    public void The_host_and_a_guest_are_told_who_they_are()
    {
        var host = Lines(new TogetherOptions(true, "", Name: "Саша"));
        Assert.Equal(["eck-net 1", "name Саша", "content 1234abcd", "host - 27960 4", "shots 3 90"], host.Take(5));
        var guest = Lines(new TogetherOptions(false, "192.168.1.5", 28000, "Guest"));
        Assert.Equal("join 192.168.1.5 28000", guest[3]);
        // two games on one computer: nothing is late, and nothing goes out of it
        Assert.Equal(["host 127.0.0.1 27960 4", "shots 2 50"], Lines(new TogetherOptions(true, TogetherFile.ThisComputer)).Skip(3).Take(2));
        // what is said in the game, in both its languages, with a place for the name
        foreach (var word in new[] { "came", "gone", "lost", "content", "version", "fell" })
        {
            Assert.Single(host, l => l.StartsWith($"say {word} ", StringComparison.Ordinal));
            Assert.Single(host, l => l.StartsWith($"en say {word} ", StringComparison.Ordinal));
        }
        Assert.Contains("%", host.First(l => l.StartsWith("say came ", StringComparison.Ordinal)));
        // a line longer than the module keeps would be cut
        Assert.All(host, l => Assert.True(l.Length < 150, l));

        Assert.Throws<ArgumentException>(() => TogetherFile.Write(new TogetherOptions(false, "", Name: "x"), 0));
        Assert.Throws<ArgumentException>(() => TogetherFile.Write(new TogetherOptions(true, "", 0, "x"), 0));
        Assert.Throws<ArgumentException>(() => TogetherFile.Write(new TogetherOptions(true, "", Name: "a\nhost - 1 4"), 0));
        Assert.Throws<ArgumentException>(() => TogetherFile.Write(new TogetherOptions(true, "", Name: new string('я', TogetherFile.NameMax + 1)), 0));
        Assert.Throws<ArgumentException>(() => TogetherFile.Write(new TogetherOptions(false, "1.2.3.4 5\nmirror 1 1 1 1", Name: "x"), 0));
    }

    [Theory]
    [InlineData("192.168.1.5", "192.168.1.5", 27960)]
    [InlineData(" 192.168.1.5:28000 ", "192.168.1.5", 28000)]
    [InlineData("friend.example.org", "friend.example.org", 27960)]
    [InlineData("localhost:1", "localhost", 1)]
    [InlineData("300.1.2.3", null, 0)]
    [InlineData("1.2.3", null, 0)]
    [InlineData("1.2.3.4:0", null, 0)]
    [InlineData("1.2.3.4:70000", null, 0)]
    [InlineData("1.2.3.4:x", null, 0)]
    [InlineData("два слова", null, 0)]
    [InlineData("a b", null, 0)]
    [InlineData("", null, 0)]
    [InlineData("-a", null, 0)]
    public void An_address_is_read_as_people_write_it(string text, string? host, int port)
    {
        var read = TogetherFile.Parse(text);
        Assert.Equal(host, read?.Host);
        Assert.Equal(port, read?.Port ?? 0);
    }

    [Fact]
    public void The_same_level_gives_the_same_number_and_another_another()
    {
        static BuiltLevel L(string path, params byte[] data) => new("x", AssetPath.Parse(path), data, 1);
        var a = L("Resource.rpk/exanima01.rfc", 1, 2, 3);
        var b = L("Resource.rpk/objdb.rdb", 4, 5);
        uint both = TogetherFile.Content([a, b]);
        Assert.Equal(both, TogetherFile.Content([b, a]));
        Assert.NotEqual(both, TogetherFile.Content([a]));
        Assert.NotEqual(both, TogetherFile.Content([a, L("Resource.rpk/objdb.rdb", 4, 6)]));
        Assert.NotEqual(both, TogetherFile.Content([a, b], "ability"));
    }

    [Fact]
    public void The_addresses_of_this_computer_have_none_of_nowhere()
    {
        var mine = TogetherFile.Addresses();
        Assert.All(mine, a => Assert.NotNull(TogetherFile.Parse(a.Address)));
        Assert.DoesNotContain(mine, a => a.Address.StartsWith("127.", StringComparison.Ordinal) || a.Address.StartsWith("169.254.", StringComparison.Ordinal));
        Assert.Equal(mine.OrderByDescending(a => a.Near).Select(a => a.Near), mine.Select(a => a.Near));
    }

    [SkippableFact]
    public void A_copy_for_a_game_together_lets_another_run_beside_it()
    {
        var game = RealGame.Require();
        var exe = File.ReadAllBytes(game.ExePath);
        Assert.Null(ExePatching.Check(exe, [TogetherFile.AnotherGame]));
        Assert.Equal(TogetherFile.AnotherGame.Original, exe.AsSpan((int)TogetherFile.AnotherGame.Offset, 3).ToArray());
        // together with everything else F5 changes in the copy's exe: no two of them in one place
        var all = GameFixes.Patches().Append(TogetherFile.AnotherGame).OrderBy(p => p.Offset).ToList();
        Assert.All(all.Zip(all.Skip(1)), p => Assert.True(p.First.Offset + p.First.Original.Length <= p.Second.Offset, $"{p.First.Id} {p.Second.Id}"));
        // the module's file goes beside the others and leaves them as they are
        var files = TogetherFile.With(new Dictionary<string, byte[]> { [PlayFile.FileName] = [1] }, new TogetherOptions(true, TogetherFile.ThisComputer, Name: "Саша"), 7)!;
        Assert.Equal(new[] { PlayFile.FileName, TogetherFile.FileName }.Order(), files.Keys.Order());
        Assert.Null(TogetherFile.With(null, null, 7));
    }
}
