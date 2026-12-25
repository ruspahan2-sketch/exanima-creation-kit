using System.Text.Json;
using Eck.Core.Diagnostics;

namespace Eck.Core.Projects;

/// <summary>The camera of a level as it was left.</summary>
public sealed class WorkspaceView
{
    /// <summary>The free camera; else the character's one, of which only the wheel's zoom is remembered.</summary>
    public bool Free { get; set; }
    public float[] Eye { get; set; } = [];
    public float Yaw { get; set; }
    public float Pitch { get; set; }
    public float Distance { get; set; }
    public bool Parallel { get; set; }
    public float Zoom { get; set; }
}

/// <summary>
/// The editor as the user left it in a project (0.9.58): windows, tabs, the ticks of «Вид», cameras, the open level. As Blender keeps its screen in a
/// .blend, each project keeps its own; it is written by itself, into the project's folder, and is not a part of the mod.
/// </summary>
public sealed class Workspace
{
    public const string FileName = "workspace.json";

    /// <summary>Widths and heights of the panels of the main window.</summary>
    public Dictionary<string, double> Panels { get; set; } = new();
    /// <summary>The panels closed.</summary>
    public List<string> Closed { get; set; } = new();
    /// <summary>Other windows, by their kind: x, y, width, height.</summary>
    public Dictionary<string, double[]> Windows { get; set; } = new();
    /// <summary>Ticks: what is shown and how the view behaves.</summary>
    public Dictionary<string, bool> Ticks { get; set; } = new();
    /// <summary>What is chosen in tabs and lists.</summary>
    public Dictionary<string, string> Chosen { get; set; } = new();
    /// <summary>Angles and steps.</summary>
    public Dictionary<string, double> Numbers { get; set; } = new();
    /// <summary>The groups folded in the scene's list.</summary>
    public List<string> Folded { get; set; } = new();
    /// <summary>The level that was open (the start room by its own name); null — none was.</summary>
    public string? Level { get; set; }
    /// <summary>The cameras, by the level.</summary>
    public Dictionary<string, WorkspaceView> Views { get; set; } = new();

    public static string PathOf(EckProject project) => Path.Combine(project.Directory, FileName);

    /// <summary>What the project remembers; null — nothing yet (or the file does not read: the editor stays as it is).</summary>
    public static Workspace? Load(EckProject project)
    {
        var path = PathOf(project);
        if (!File.Exists(path))
            return null;
        try
        {
            return EckJson.Load<Workspace>(path);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Log.Warn("project", $"{FileName} не прочитан ({ex.Message}): окна остаются как сейчас");
            return null;
        }
    }

    /// <summary>Written into the project when it is not what the file says already; true — it was.</summary>
    public bool Save(EckProject project)
    {
        var path = PathOf(project);
        try
        {
            string now = EckJson.Write(this);
            if (!Directory.Exists(project.Directory) || File.Exists(path) && File.ReadAllText(path) == now)
                return false;
            EckJson.Save(path, this, null);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("project", $"{FileName} не записан: {ex.Message}");
            return false;
        }
    }
}
