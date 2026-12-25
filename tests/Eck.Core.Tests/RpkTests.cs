using System.Text;
using Eck.Core.Formats.Rpk;
using Eck.Core.IO;

namespace Eck.Core.Tests;

public class RpkTests
{
    private static RpkItem Item(string name, string text) => new(name, RpkSource.FromBytes(Encoding.ASCII.GetBytes(text)));

    [Fact]
    public void Build_then_read_back_gives_sorted_lowercase_table_and_same_data()
    {
        var bytes = RpkWriter.Build([Item("zeta", "last"), Item("alpha", "first"), Item("mid dle", "space"), Item("b", "")]);
        using var a = RpkArchive.FromMemory(bytes, "test");
        Assert.True(a.IsSorted);
        Assert.False(a.HasUppercase);
        Assert.Equal(["alpha", "b", "mid dle", "zeta"], a.Entries.Select(e => e.Name));
        Assert.Equal("first", Encoding.ASCII.GetString(a.Read(a.Find("ALPHA")!)));
        Assert.Equal("", Encoding.ASCII.GetString(a.Read(a.Find("b")!)));
        Assert.Equal("space", Encoding.ASCII.GetString(a.Read(a.Find("mid dle")!)));
    }

    [Fact]
    public void Byte_order_sorting_matches_the_game_binary_search()
    {
        // '_' (0x5F) sorts before lowercase letters, ' ' (0x20) before digits: plain byte order, as the game compares.
        var bytes = RpkWriter.Build([Item("a_b", "1"), Item("a b", "2"), Item("a1", "3"), Item("ab", "4")]);
        using var a = RpkArchive.FromMemory(bytes, "test");
        Assert.Equal(["a b", "a1", "a_b", "ab"], a.Entries.Select(e => e.Name));
    }

    [Theory]
    [InlineData("UPPER")]
    [InlineData("seventeen_chars_x")]
    [InlineData("")]
    [InlineData("кириллица")]
    public void Invalid_names_are_rejected(string name)
    {
        Assert.Throws<ArgumentException>(() => RpkWriter.Build([Item(name, "x")]));
    }

    [Fact]
    public void Duplicate_names_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => RpkWriter.Build([Item("same", "1"), Item("same", "2")]));
    }

    [Fact]
    public void Sixteen_character_names_round_trip()
    {
        var bytes = RpkWriter.Build([Item("exactly_16_chars", "x")]);
        using var a = RpkArchive.FromMemory(bytes, "test");
        Assert.Equal("exactly_16_chars", a.Entries[0].Name);
    }

    [Fact]
    public void Nested_package_opens_from_an_entry()
    {
        var inner = RpkWriter.Build([Item("mat", "data")]);
        var outer = RpkWriter.Build([new RpkItem("lib.rml", RpkSource.FromBytes(inner)), Item("other", "x")]);
        using var a = RpkArchive.FromMemory(outer, "outer");
        using var n = a.OpenNested(a.Find("lib.rml")!);
        Assert.Equal("data", Encoding.ASCII.GetString(n.Read(n.Find("mat")!)));
        Assert.Equal("outer/lib.rml", n.DisplayName);
    }

    [Fact]
    public void Rebuild_replaces_adds_and_removes_entries()
    {
        using var t = new TempDir();
        var src = t.Sub("src.rpk");
        RpkWriter.Write(src, [Item("keep", "k"), Item("change", "old"), Item("drop", "d")]);
        using var a = RpkArchive.Open(src);
        var items = RpkWriter.Rebuild(a, new Dictionary<string, byte[]> { ["change"] = "new"u8.ToArray(), ["Added"] = "a"u8.ToArray() }, ["drop"]);
        var bytes = RpkWriter.Build(items);
        using var b = RpkArchive.FromMemory(bytes, "out");
        Assert.Equal(["added", "change", "keep"], b.Entries.Select(e => e.Name));
        Assert.Equal("new", Encoding.ASCII.GetString(b.Read(b.Find("change")!)));
    }

    [Fact]
    public void Corrupt_table_is_reported_not_crashing()
    {
        var bytes = RpkWriter.Build([Item("a", "1234")]);
        bytes[4] = 0xFF; // table size
        Assert.Throws<EckFormatException>(() => RpkArchive.FromMemory(bytes, "bad"));
        Assert.Throws<EckFormatException>(() => RpkArchive.FromMemory([1, 2, 3], "short"));
    }

    [SkippableFact]
    public void Writing_to_a_hard_link_never_changes_the_linked_original()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var t = new TempDir();
        var original = t.Sub("original.rpk");
        RpkWriter.Write(original, [Item("x", "original data")]);
        var before = File.ReadAllBytes(original);
        var link = t.Sub("link.rpk");
        SafeFiles.CreateHardLink(link, original);
        Assert.Equal(2, SafeFiles.GetLinkCount(original));

        RpkWriter.Write(link, [Item("x", "changed")]);

        Assert.Equal(before, File.ReadAllBytes(original));
        Assert.Equal(1, SafeFiles.GetLinkCount(original));
        using var a = RpkArchive.Open(link);
        Assert.Equal("changed", Encoding.ASCII.GetString(a.Read(a.Entries[0])));
    }

    [SkippableFact]
    public void Real_packages_are_sorted_and_readable()
    {
        var game = RealGame.Require();
        foreach (var path in game.PackagePaths)
        {
            using var a = RpkArchive.Open(path);
            Assert.True(a.IsSorted, path);
            Assert.False(a.HasUppercase, path);
            Assert.NotEmpty(a.Entries);
        }
    }
}
