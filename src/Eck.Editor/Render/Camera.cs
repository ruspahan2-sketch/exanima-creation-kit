using System.Numerics;

namespace Eck.Editor.Render;

/// <summary>
/// A camera in game units (≈ cm, Y up). Yaw 0 looks along −Z, positive yaw turns right (towards +X); positive
/// pitch looks up (±90° is straight up or down). It keeps a view centre <see cref="Distance"/> ahead of it, the way
/// Blender's view does: turning and zooming go about that point. Perspective, or orthographic with the same size at
/// the view centre.
/// </summary>
public sealed class Camera
{
    public const float MaxPitch = MathF.PI / 2;

    public Vector3 Position { get; set; } = new(0, 400, 800);
    public float Yaw { get; set; }
    public float Pitch { get; set; } = -0.4f;
    public float FovDegrees { get; set; } = 50f;
    public float Near { get; set; } = 5f;
    public float Far { get; set; } = 80000f;
    /// <summary>How far ahead the view centre is.</summary>
    public float Distance { get; set; } = 600f;
    /// <summary>Parallel projection (no perspective), as large as the perspective view is at the view centre.</summary>
    public bool Orthographic { get; set; }

    /// <summary>The view centre: the point the view turns about.</summary>
    public Vector3 Pivot => Position + Forward * Distance;
    /// <summary>Height of the view at the view centre, game units (the orthographic view shows exactly this much).</summary>
    public float HeightAtPivot => 2f * Distance * MathF.Tan(FovDegrees * MathF.PI / 360f);
    /// <summary>Where the lighting sees the scene from: the camera, or far behind it for a parallel view.</summary>
    public Vector3 Eye => Orthographic ? Position - Forward * 100000f : Position;

    public Vector3 Forward => Direction(Yaw, Pitch);
    public Vector3 Right => new(MathF.Cos(Yaw), 0, MathF.Sin(Yaw));
    public Vector3 Up => Vector3.Normalize(Vector3.Cross(Right, Forward));

    public static Vector3 Direction(float yaw, float pitch) =>
        new(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), -MathF.Cos(yaw) * MathF.Cos(pitch));

    /// <summary>Points the camera from where it is at <paramref name="target"/>.</summary>
    public void LookAt(Vector3 target)
    {
        var d = target - Position;
        if (d.LengthSquared() < 1e-6f)
            return;
        d = Vector3.Normalize(d);
        Pitch = MathF.Asin(Math.Clamp(d.Y, -1f, 1f));
        Yaw = MathF.Atan2(d.X, -d.Z);
    }

    /// <summary>Uses the camera's own up vector, so looking straight down or up works too.</summary>
    public Matrix4x4 View => Matrix4x4.CreateLookAt(Position, Position + Forward, Up);

    public Matrix4x4 Projection(float aspect) => Orthographic
        // the parallel view has no eye point: it shows a slab in front of and behind the camera
        ? Parallel(HeightAtPivot * aspect, HeightAtPivot, -Far * 0.5f, Far * 0.5f)
        : Perspective(FovDegrees * MathF.PI / 180f, aspect, Near, Far);

    public Matrix4x4 ViewProjection(float aspect) => View * Projection(aspect);

    /// <summary>OpenGL perspective (depth −1…1) in the row-vector form System.Numerics uses.</summary>
    public static Matrix4x4 Perspective(float fovY, float aspect, float near, float far)
    {
        float f = 1f / MathF.Tan(fovY / 2f);
        return new Matrix4x4(
            f / aspect, 0, 0, 0,
            0, f, 0, 0,
            0, 0, (far + near) / (near - far), -1,
            0, 0, 2f * far * near / (near - far), 0);
    }

    /// <summary>OpenGL parallel projection (depth −1…1), row-vector form.</summary>
    public static Matrix4x4 Parallel(float width, float height, float near, float far) => new(
        2f / width, 0, 0, 0,
        0, 2f / height, 0, 0,
        0, 0, 2f / (near - far), 0,
        0, 0, (far + near) / (near - far), 1);

    /// <summary>World ray through a point of the view (pixels from the top left).</summary>
    public (Vector3 Origin, Vector3 Direction) Ray(float x, float y, float width, float height)
    {
        float aspect = width / Math.Max(1f, height);
        if (!Matrix4x4.Invert(ViewProjection(aspect), out var inv))
            return (Position, Forward);
        float nx = x / width * 2f - 1f;
        float ny = 1f - y / height * 2f;
        var a = Vector4.Transform(new Vector4(nx, ny, -1f, 1f), inv);
        var b = Vector4.Transform(new Vector4(nx, ny, 1f, 1f), inv);
        var pa = new Vector3(a.X, a.Y, a.Z) / a.W;
        var pb = new Vector3(b.X, b.Y, b.Z) / b.W;
        return (pa, Vector3.Normalize(pb - pa));
    }

    /// <summary>Screen point (pixels from the top left) of a world point; null when it is behind the camera.</summary>
    public Vector2? Project(Vector3 world, float width, float height)
    {
        var clip = Vector4.Transform(new Vector4(world, 1f), ViewProjection(width / Math.Max(1f, height)));
        if (clip.W <= 0.001f)
            return null;
        return new Vector2((clip.X / clip.W * 0.5f + 0.5f) * width, (0.5f - clip.Y / clip.W * 0.5f) * height);
    }

    public Camera Clone() => new()
    {
        Position = Position, Yaw = Yaw, Pitch = Pitch, FovDegrees = FovDegrees, Near = Near, Far = Far,
        Distance = Distance, Orthographic = Orthographic,
    };

    /// <summary>Puts the camera where it sees <paramref name="pivot"/> as its view centre from its current angle.</summary>
    public void LookAtPivot(Vector3 pivot) => Position = pivot - Forward * Distance;

    /// <summary>
    /// Blend between two camera poses (t from 0 to 1): the view centre, the distance to it and the angles glide (the
    /// shorter way round for yaw), so a turn about a point stays a turn about it. The projection is the target's.
    /// </summary>
    public static Camera Lerp(Camera a, Camera b, float t)
    {
        float dy = b.Yaw - a.Yaw;
        while (dy > MathF.PI) dy -= 2 * MathF.PI;
        while (dy < -MathF.PI) dy += 2 * MathF.PI;
        var cam = new Camera
        {
            Yaw = a.Yaw + dy * t,
            Pitch = a.Pitch + (b.Pitch - a.Pitch) * t,
            FovDegrees = a.FovDegrees + (b.FovDegrees - a.FovDegrees) * t,
            Near = b.Near,
            Far = b.Far,
            Distance = a.Distance + (b.Distance - a.Distance) * t,
            Orthographic = b.Orthographic,
        };
        cam.LookAtPivot(Vector3.Lerp(a.Pivot, b.Pivot, t));
        return cam;
    }
}

/// <summary>
/// The game's camera in play (class TNavCameraControl, read from the exe; work/research/r4/REPORT.md §9.2): it
/// stays 2000 units from the character and zooms by narrowing its field of view — vertical FOV
/// = 45° × (zoom / 2000) × √(1.6 / aspect), zoom 800…2000 in 5 steps of 240, 1300 at the start (27.7° on 16:9);
/// it looks down at least 0.8 + (zoom − 1000) × 0.000125 rad (48° at the start); near 100, far 12500.
/// </summary>
public sealed class CharacterCamera
{
    /// <summary>Point the camera looks at above the feet: the game follows the body's root node (height not read; by eye).</summary>
    public const float TargetHeight = 110f;
    public const float GameDistance = 2000f;
    public const float MinZoom = 800f, MaxZoom = 2000f, ZoomStep = 240f, StartZoom = 1300f;
    public const float GameNear = 100f, GameFar = 12500f;

    /// <summary>The game's zoom value: 800 (closest) … 2000.</summary>
    public float Zoom { get; set; } = StartZoom;
    /// <summary>Width / height of the view (the field of view depends on it as in the game).</summary>
    public float Aspect { get; set; } = 16f / 9f;
    /// <summary>The camera's distance to the character: fixed in the game.</summary>
    public float Distance => GameDistance;
    /// <summary>Looking down, radians: the game's lower limit for the zoom (it starts there).</summary>
    public float Pitch => -(0.8f + Math.Max(Zoom - 1000f, 0f) * 0.000125f);
    /// <summary>
    /// The field of view the user set instead of the game's, degrees at the start zoom (the wheel's zoom still narrows
    /// it in proportion, as in the game); null — the game's.
    /// </summary>
    public float? FovOverride { get; set; }
    public float FovDegrees => FovOverride is { } own ? Math.Clamp(own * Zoom / StartZoom, 10f, 120f) : FovFor(Zoom, Aspect);

    public static float FovFor(float zoom, float aspect) =>
        Math.Clamp(45f * (zoom / GameDistance) * MathF.Sqrt(1.6f / Math.Max(aspect, 0.1f)), 10f, 100f);

    /// <summary>Wheel clicks as the game counts them (FUN_100092790): positive — closer, one step of 240 a click.</summary>
    public void Step(float clicks)
    {
        int index = (int)MathF.Round((Zoom - MinZoom) / ZoomStep) - (int)MathF.Round(clicks);
        Zoom = MinZoom + Math.Clamp(index, 0, (int)((MaxZoom - MinZoom) / ZoomStep)) * ZoomStep;
    }

    public Camera For(Vector3 characterFeet, float characterYaw)
    {
        var target = characterFeet + new Vector3(0, TargetHeight, 0);
        var dir = Camera.Direction(characterYaw, Pitch);
        // the view centre is the character: a free camera made from this one turns about it
        var cam = new Camera
        {
            FovDegrees = FovDegrees, Yaw = characterYaw, Pitch = Pitch, Distance = Distance, Near = GameNear, Far = GameFar,
        };
        cam.Position = target - dir * Distance;
        return cam;
    }
}
