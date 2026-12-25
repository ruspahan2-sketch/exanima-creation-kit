using System.Text.Json;
using Eck.Core.Assets;
using Eck.Core.Levels.Island;
using Eck.Core.Projects;

namespace Eck.Core.Levels;

/// <summary>
/// The levels of the kit's own that a new game can begin in (0.9.75): the island (<see cref="IslandLevel"/>), which every project begins with, and the small room of before (<see cref="StartRoomLevel"/>),
/// kept to try things in. Neither is a file of the game: either takes the place of exanima01 in a test copy or a mod. A project edits them like any level, each under a name of its own; one that had
/// changed the room before there was an island goes on with its room.
/// </summary>
public static class StartLevels
{
    /// <summary>What the project begins with, when somebody has chosen it.</summary>
    public const string RelativePath = "levels/start.json";

    public static AssetPath Room => StartRoomLevel.ProjectSource;
    public static readonly AssetPath Island = new(StartRoomLevel.ProjectSource.Package, "island.rfc");

    public static bool IsIsland(AssetPath path) => Same(path, Island);
    public static bool IsRoom(AssetPath path) => Same(path, Room);

    private static bool Same(AssetPath a, AssetPath b) =>
        string.Equals(a.Package, b.Package, StringComparison.OrdinalIgnoreCase) && string.Equals(a.Entry, b.Entry, StringComparison.OrdinalIgnoreCase) && a.Inner == null;

    public static string TitleOf(AssetPath path) => IsIsland(path) ? "остров" : "стартовая комната";

    private sealed class Choice
    {
        public string Start { get; set; } = "";
    }

    /// <summary>The level a project begins with: what was chosen in it, else its own changed room, else the island.</summary>
    public static AssetPath Of(EckProject? project)
    {
        if (project == null)
            return Island;
        try
        {
            if (project.ScenePath(RelativePath) is var file && File.Exists(file) && JsonSerializer.Deserialize<Choice>(File.ReadAllText(file)) is { Start.Length: > 0 } choice)
                return choice.Start.Equals("room", StringComparison.OrdinalIgnoreCase) ? Room : Island;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Diagnostics.Log.Warn("project", $"{RelativePath}: {ex.Message}");
        }
        return project.FindLevel(Room) != null && project.FindLevel(Island) == null ? Room : Island;
    }

    /// <summary>The project goes on with its room only because somebody had changed that room before there was an island: nobody has been asked.</summary>
    public static bool NobodyAsked(EckProject project) => !File.Exists(project.ScenePath(RelativePath)) && project.FindLevel(Room) != null && project.FindLevel(Island) == null;

    public static void Choose(EckProject project, AssetPath level)
    {
        if (Of(project).Equals(level))
            return;
        project.SaveBeside(project.ScenePath(RelativePath), JsonSerializer.SerializeToUtf8Bytes(new Choice { Start = IsRoom(level) ? "room" : "island" }));
    }
}
