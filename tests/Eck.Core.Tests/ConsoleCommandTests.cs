using Eck.Core.Diagnostics;

namespace Eck.Core.Tests;

/// <summary>The editor console's line (0.9.24): words, quotes, a leading «eck», the editor's places.</summary>
public sealed class ConsoleCommandTests
{
    [Fact]
    public void A_line_splits_like_a_command_line()
    {
        Assert.Equal(["items", "show", "12"], ConsoleCommand.Split("  items   show 12 "));
        Assert.Equal(["items", "set", "D:\\Моды\\Мой мод", "12", "name", "Butcher's Falchion"],
            ConsoleCommand.Split("items set \"D:\\Моды\\Мой мод\" 12 name \"Butcher's Falchion\""));
        Assert.Equal(["a", "", "b"], ConsoleCommand.Split("a \"\" b"));
        Assert.Equal(["say \"hi\""], ConsoleCommand.Split("\"say \\\"hi\\\"\""));
        Assert.Equal(["--name=Мой мод"], ConsoleCommand.Split("--name=\"Мой мод\""));
        Assert.Empty(ConsoleCommand.Split("   "));
        Assert.Equal("кавычка не закрыта", Assert.Throws<ArgumentException>(() => ConsoleCommand.Split("items show \"12")).Message);
    }

    [Fact]
    public void Places_are_filled_in_and_a_leading_eck_is_dropped()
    {
        var places = new Dictionary<string, string?>
        {
            ["{проект}"] = "C:\\Users\\u\\Documents\\ECK Projects\\Мой мод",
            ["{игра}"] = "D:\\Steam\\Exanima",
            ["{копия}"] = null,
        };
        Assert.Equal(["items", "set", "C:\\Users\\u\\Documents\\ECK Projects\\Мой мод", "12", "name", "X"],
            ConsoleCommand.Prepare("eck items set {проект} 12 name X", places));
        Assert.Equal(["info"], ConsoleCommand.Prepare("ECK.exe info", places));
        Assert.Equal(["level", "export", "D:\\Steam\\Exanima\\out.rfc"], ConsoleCommand.Prepare("level export \"{игра}\\out.rfc\"", places));
        Assert.Equal(["{нечто}"], ConsoleCommand.Prepare("{нечто}", places)); // not a place: as typed
        var ex = Assert.Throws<ArgumentException>(() => ConsoleCommand.Prepare("runtime {копия}", places));
        Assert.StartsWith("{копия}: папка тестовой копии", ex.Message);
        Assert.Empty(ConsoleCommand.Prepare("eck", places));
    }
}
