using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Levels;
using Eck.Editor.Render;

namespace Eck.Editor.Scene;

/// <summary>
/// The scene the editor opens with: the kit's start room exactly as the game gets it (<see cref="StartRoomLevel"/>).
/// A closed room of 3 × 3 cells (18 × 18 m) of the main menu room's walls and floor, four lit torches in wall
/// holders, weapons and shields and a lit torch on the floor by the player, the opponent (a creature of the room), and
/// the character. «Запустить игру» (F5) starts a new game in this same room, from where the character stands.
/// </summary>
public static class StartRoom
{
    /// <summary>Layer of the opponent's stand-in.</summary>
    public const string OpponentLayer = "creatures";

    /// <summary>Where the character stands: the player's point of a new story game (first start option).</summary>
    public static Vector3 CharacterFeet => StoryStart.Player;

    /// <summary>
    /// Which way the character camera looks: along −X, like the game's camera when a new game begins in this room
    /// (screen up = −X, screen right = −Z: read off the places of the room's items in the game's picture, 2026-12-20).
    /// </summary>
    public const float CameraYaw = -MathF.PI / 2;

    /// <summary>The torch a new game lays next to the player (template 31, model TorchA02).</summary>
    public static readonly AssetPath StartTorchModel = new(LevelObjects.Library, "TorchA02");

    /// <summary>
    /// What an editor-only object of the scene stands for (the list and the properties show it): the player's character, whose
    /// place the user changes (<see cref="Start"/>), and the torch the game's own code lays.
    /// </summary>
    public sealed class Marker(string title, string details) : LevelView.IBody
    {
        public string Title { get; } = title;
        public string Details { get; } = details;
        /// <summary>The place the game begins at, when this is the character.</summary>
        public LevelStart? Start { get; set; }
        /// <summary>Bodies asked for so far: only the last one comes into the view.</summary>
        public int BodyVersion { get; set; }
        public Matrix4x4? Stands => Start?.Matrix;
        public Matrix4x4 Built { get; set; } = Matrix4x4.Identity;
        public Matrix4x4 Shown { get; set; } = Matrix4x4.Identity;
    }

    public static Marker Player() => new("Персонаж (вы)",
        "С этого места начинается игра по F5: персонаж сразу стоит здесь и смотрит туда же. Двигайте его мышью или G, поворачивайте — R. " +
        "Ниже — кто он, что на нём, что он умеет.");

    public static readonly Marker StartTorch = new("Факел новой игры (горит)",
        "Его кладёт рядом с персонажем сама игра, в уровне его нет: место (8045, 4.7, 4075) из кода игры; " +
        "углы (−48°, 110°, 88°) и порядок поворотов (X, затем Z, затем Y) оттуда же.");

    /// <summary>
    /// Body yaw (radians, as <see cref="WorldBuilder.AddCharacter"/> turns the model) that faces <paramref name="direction"/>.
    /// The front of the game's bodies is +Z (toes and nose), and so the game itself takes a direction's angle:
    /// atan2(x, z) (FUN_100019f00) [VERIFIED]. Up to 0.9.44 the front was taken for −Z: standing bodies were shown
    /// turned round (the records were right).
    /// </summary>
    public static float YawFacing(Vector3 direction) => MathF.Atan2(direction.X, direction.Z);

    /// <summary>Models of burning torches (TorchA02, and TorchA01, whose pictures the game does not ship).</summary>
    public static bool IsTorch(string? model) =>
        model != null && model.StartsWith("torch", StringComparison.OrdinalIgnoreCase);
}
