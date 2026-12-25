using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Game;
using Eck.Core.Levels;

namespace Eck.Core.Tests;

/// <summary>The doorway of the start room's walls leads somewhere (0.9.57): the black sheet behind it stands above the opening in the copies.</summary>
public class DoorwayPiecesTests
{
    [SkippableFact]
    public void Only_the_menus_wall_set_has_a_black_sheet_in_its_doorway()
    {
        using var game = GameData.Open(RealGame.Require());
        var shut = new List<string>();
        int sets = 0;
        foreach (var e in game.Package("Resource.rpk").Entries.Where(e => e.Name.StartsWith("gews_", StringComparison.OrdinalIgnoreCase)))
        {
            sets++;
            var path = new AssetPath("Resource.rpk", e.Name);
            var file = RfcReader.Parse(game.Read(path));
            int opened = DoorwayPieces.Mend(file);
            if (opened > 0)
                shut.Add($"{e.Name} {opened}");
            else
                Assert.True(RfcWriter.Write(file).AsSpan().SequenceEqual(game.Read(path)), e.Name);
        }
        Assert.True(sets >= 29, $"{sets}");
        Assert.Equal(["gews_uwa02.rfc 1"], shut);
    }

    [SkippableFact]
    public void The_sheet_is_lifted_and_nothing_else_is_touched()
    {
        using var game = GameData.Open(RealGame.Require());
        var data = game.Read(new AssetPath("Resource.rpk", "gews_uwa02.rfc"));
        var file = RfcReader.Parse(data);
        Assert.Equal(1, DoorwayPieces.Mend(file));
        var written = RfcWriter.Write(file);
        Assert.Equal(data.Length, written.Length);
        // four numbers at most: the two lower corners of the sheet (their heights; the rest of a corner stays to the bit or to a rounding)
        int changed = Enumerable.Range(0, data.Length).Count(i => data[i] != written[i]);
        Assert.InRange(changed, 2, 24);
        Assert.Equal(0, DoorwayPieces.Mend(RfcReader.Parse(written)));
    }

    [SkippableFact]
    public void A_build_gets_the_set_only_when_a_level_has_such_a_doorway()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        var room = StartRoomLevel.EditableFile(game, globals);
        BuiltLevel Built(byte[] data) => new("комната", StoryStart.Level, data, 0);
        var plain = new List<BuiltLevel> { Built(room) };
        Assert.Empty(DoorwayPieces.Open(game, plain));
        Assert.Single(plain);

        // the room of the user's point 28: a doorway cut in the start room's wall
        var doc = new LevelDocument(StartRoomLevel.ProjectSource, room);
        var grid = doc.Grid!;
        int cell = Enumerable.Range(0, grid.CellCount).First(i => (grid.Walls[i] & GridBrush.Built) != 0 && (grid.Walls[i] & 0xF) != 0);
        grid.Walls[cell] = grid.Walls[cell] & ~0xFu | (uint)GridSide.Doorway;
        var cut = RfcReader.Parse(room);
        cut.Grid!.Walls = grid.Walls;
        var built = new List<BuiltLevel> { Built(RfcWriter.Write(cut)) };
        Assert.Single(DoorwayPieces.Open(game, built));
        Assert.Equal(new AssetPath("Resource.rpk", "gews_uwa02.rfc"), built[1].Target);
        Assert.False(LevelScene.IsLevel(RfcReader.Parse(built[1].Data)));
        // once more on the same build: nothing is left to do
        Assert.Empty(DoorwayPieces.Open(game, built));
        Assert.Equal(2, built.Count);
    }
}
