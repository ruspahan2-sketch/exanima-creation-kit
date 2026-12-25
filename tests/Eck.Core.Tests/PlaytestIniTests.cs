using Eck.Core.Playtest;

namespace Eck.Core.Tests;

public sealed class PlaytestIniTests
{
    [Fact]
    public void Muted_copy_has_no_volume_and_no_music()
    {
        var ini = PlaytestBuilder.IniFor(new PlaytestOptions(Mute: true, Music: true));
        Assert.Equal("0", ini["Volume"]);
        Assert.Equal("0", ini["Music"]);
    }

    [Fact]
    public void Copy_with_sound_never_writes_zero_volume_and_sets_music_as_asked()
    {
        var on = PlaytestBuilder.IniFor(new PlaytestOptions(Mute: false, Music: true));
        Assert.NotEqual("0", on.GetValueOrDefault("Volume"));
        Assert.Equal("1", on["Music"]);
        var off = PlaytestBuilder.IniFor(new PlaytestOptions(Mute: false, Music: false));
        Assert.Equal("0", off["Music"]);
        // no choice: the player's own Music line stays
        Assert.False(PlaytestBuilder.IniFor(new PlaytestOptions(Mute: false)).ContainsKey("Music"));
    }
}
