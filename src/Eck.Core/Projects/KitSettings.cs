using System.Text.Json;
using Eck.Core.Diagnostics;

namespace Eck.Core.Projects;

/// <summary>Editor settings of this computer (not of a project): game folder, recent projects, window.</summary>
public sealed class KitSettings
{
    public const int MaxRecent = 10;

    public string? GamePath { get; set; }
    /// <summary>The interface is English (0.9.60); null — nobody has chosen: Russian where Windows speaks it, else English.</summary>
    public bool? English { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool SpeaksEnglish => English ?? Language.Tongue.EnglishAtFirst;
    public List<string> RecentProjects { get; set; } = new();
    public string? LastProject { get; set; }
    public string? ProjectsFolder { get; set; }
    public string? LastExportFolder { get; set; }
    /// <summary>Where the playtest copy of the game is prepared (must be on the game's drive, outside the game folder).</summary>
    public string? PlaytestFolder { get; set; }
    /// <summary>The co-op mod's launcher ("Exanima Co-op.exe" where the user unpacked UEMM), see Coop.CoopMod.</summary>
    public string? CoopLauncher { get; set; }
    /// <summary>The test copy's new game begins in the kit's start room (it takes exanima01's place in the copy).</summary>
    public bool PlaytestStartRoom { get; set; } = true;
    /// <summary>The test copy's new game begins in the kit's test level (Systems Test Facility); before <see cref="PlaytestStartRoom"/>.</summary>
    public bool PlaytestFacility { get; set; }
    /// <summary>F5 goes straight into the game: no logos, main menu or character screen (patched exe of the copy).</summary>
    public bool PlaytestQuickStart { get; set; } = true;
    /// <summary>The test copy plays sound (the player's volume, 100 when it is 0).</summary>
    public bool PlaytestSound { get; set; } = true;
    /// <summary>The test copy plays music (ini key Music = 1).</summary>
    public bool PlaytestMusic { get; set; } = true;
    /// <summary>The game started by F5 loads the kit's runtime module (read only): the player's position shows in the 3D view.</summary>
    public bool PlaytestRuntime { get; set; } = true;
    /// <summary>The game started by F5 takes the whole screen (0.9.68); else a window of 1280 × 720.</summary>
    public bool PlaytestFullscreen { get; set; } = true;
    /// <summary>In the game started by F5: another's body (B) and slow time (N, M), 0.9.55.</summary>
    public bool PlaytestBodies { get; set; } = true;
    /// <summary>There the key G shows the game from behind the shoulder and out of the eyes; which of the views it begins with (0.9.72, point 64).</summary>
    public bool PlaytestView { get; set; } = true;
    public Playtest.PlayView PlaytestViewFirst { get; set; }
    /// <summary>There the bars of health are shown at once; else the key H shows them (0.9.68, point 55).</summary>
    public bool PlaytestBars { get; set; }
    /// <summary>The main window's panels (left, right, log): how wide or high they were left, 0.9.56.</summary>
    public Dictionary<string, double>? PanelSizes { get; set; }
    /// <summary>Plugins of userdata/plugins load when the editor starts (spec §15); off — none (after a restart).</summary>
    public bool PluginsEnabled { get; set; } = true;
    /// <summary>Who has a project with a room of its own was told that there is an island to begin with (0.9.75).</summary>
    public bool IslandOffered { get; set; }
    /// <summary>The start room has an opponent (a zombie of exanima01's creature base).</summary>
    public bool StartRoomOpponent { get; set; } = true;
    /// <summary>Author written into mods built in the editor (remembered between mods).</summary>
    public string? ModAuthor { get; set; }
    /// <summary>«Играть вместе» (0.9.66): the name over the character in the games of friends, and the host a guest came to last.</summary>
    public string? TogetherName { get; set; }
    public string? TogetherAddress { get; set; }
    /// <summary>«Играть вместе»: on the game's arena, where nobody is in the way of trying abilities on one another; else where F5 begins (0.9.68, point 57).</summary>
    public bool TogetherArena { get; set; }
    /// <summary>3D view: turn about the point under the pointer, not the view centre (Blender: Auto Depth).</summary>
    public bool NavOrbitAroundCursor { get; set; }
    /// <summary>3D view: the wheel zooms towards the pointer (Blender: Zoom to Mouse Position).</summary>
    public bool NavZoomToCursor { get; set; }
    /// <summary>3D view: Alt + left button works as the middle one (Blender: Emulate 3 Button Mouse).</summary>
    public bool NavEmulateMiddleButton { get; set; }
    /// <summary>3D view: the navigation buttons (axis ball, zoom, move, camera, projection) are shown.</summary>
    public bool NavButtons { get; set; } = true;
    /// <summary>3D view: the transform gizmo (arrows X, Y, Z, the square, the ring) at the chosen object.</summary>
    public bool TransformGizmo { get; set; } = true;
    /// <summary>3D view: the chosen objects' physics (collision spheres, centre of mass, links) drawn over them.</summary>
    public bool PhysicsMarks { get; set; }
    /// <summary>3D view: the free camera's vertical field of view, degrees (20…110).</summary>
    public float ViewFov { get; set; } = 50f;
    /// <summary>3D view: the character camera's field of view is the game's (it narrows with the wheel's zoom); else <see cref="ViewFov"/>.</summary>
    public bool CharacterFovAsGame { get; set; } = true;
    public bool SnapEnabled { get; set; } = true;
    /// <summary>Ctrl while moving: steps of this many cm (1…100).</summary>
    public float SnapStep { get; set; } = 10;
    /// <summary>Ctrl while moving puts the object on the grid's nodes (multiples of <see cref="SnapStep"/>), not steps from where it was.</summary>
    public bool SnapToGrid { get; set; }
    /// <summary>3D view: a grid on the floor round the chosen object (or the character).</summary>
    public bool ShowGrid { get; set; }
    /// <summary>The open level's unsaved edits are written into the editor's autosave folder every this many minutes; 0 — never.</summary>
    public int AutosaveMinutes { get; set; } = 5;
    /// <summary>blender.exe the user showed when the kit did not find it by itself (0.9.58).</summary>
    public string? BlenderPath { get; set; }
    /// <summary>The scene sounds as in the game: things put into it (0.9.58), fires, blows (0.9.61).</summary>
    public bool EditorSounds { get; set; } = true;
    /// <summary>How loud the scene is, per cent.</summary>
    public int EditorVolume { get; set; } = 70;
    public bool ShowLog { get; set; } = true;
    /// <summary>The editor looks like the game's windows: its font, colours, frames (read from the game at start).</summary>
    public bool GameLook { get; set; } = true;
    /// <summary>A game folder with the community Russian translation (its Exanima.exe / Resource.rpk carry Russian letters).</summary>
    public string? GameFontFolder { get; set; }
    /// <summary>The smooth font (Tenor Sans, near to the game's English one) instead of the translation's pixel font (0.9.50).</summary>
    public bool SmoothFont { get; set; }
    public int WindowWidth { get; set; }
    public int WindowHeight { get; set; }
    public bool WindowMaximized { get; set; } = true;

    public static KitSettings Load(string path)
    {
        if (!File.Exists(path))
            return new KitSettings();
        try
        {
            var s = EckJson.Load<KitSettings>(path);
            s.RecentProjects = s.RecentProjects.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxRecent).ToList();
            if (s.SnapStep <= 0 || !float.IsFinite(s.SnapStep))
                s.SnapStep = 10;
            return s;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Log.Warn("settings", $"Настройки не прочитаны ({ex.Message}), используются значения по умолчанию");
            return new KitSettings();
        }
    }

    public void Save(string path)
    {
        try
        {
            EckJson.Save(path, this, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("settings", $"Не удалось сохранить настройки: {ex.Message}");
        }
    }

    public void AddRecent(string projectDirectory)
    {
        var full = Path.GetFullPath(projectDirectory);
        RecentProjects.RemoveAll(p => string.Equals(Path.GetFullPath(p), full, StringComparison.OrdinalIgnoreCase));
        RecentProjects.Insert(0, full);
        if (RecentProjects.Count > MaxRecent)
            RecentProjects.RemoveRange(MaxRecent, RecentProjects.Count - MaxRecent);
        LastProject = full;
    }
}
