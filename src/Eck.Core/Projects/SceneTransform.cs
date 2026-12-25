using System.Numerics;

namespace Eck.Core.Projects;

/// <summary>
/// Editor transform (position, Euler angles in degrees, per-axis scale) ↔ game matrix (System.Numerics row-vector
/// form, v' = v·M, the layout of RFC nodes and level placements).
/// The order of the turns is YXZ: basis = Rotation(Y·X·Z) · Scale, i.e. a point is
/// scaled, then turned around Z (roll), X (pitch) and Y (yaw). The axes are the game's (right-handed, Y up), so the
/// editor's display and the level export use the same numbers.
/// </summary>
public static class SceneTransform
{
    private const float DegToRad = MathF.PI / 180f;
    private const float RadToDeg = 180f / MathF.PI;

    public static Matrix4x4 Compose(Vector3 position, Vector3 rotationDegrees, Vector3 scale)
    {
        var r = rotationDegrees * DegToRad;
        var m = Matrix4x4.CreateScale(scale)
              * Matrix4x4.CreateRotationZ(r.Z)
              * Matrix4x4.CreateRotationX(r.X)
              * Matrix4x4.CreateRotationY(r.Y);
        m.Translation = position;
        return m;
    }

    /// <summary>
    /// Splits a matrix into position, Euler degrees (YXZ) and per-axis
    /// scale (row lengths). Shear is dropped; a mirrored matrix gets a negative X scale. The game's level matrices
    /// are rotations with a tiny drift (row lengths 0.99–1.04), so the result is close to scale 1.
    /// </summary>
    public static (Vector3 Position, Vector3 RotationDegrees, Vector3 Scale) Decompose(Matrix4x4 m)
    {
        var x = new Vector3(m.M11, m.M12, m.M13);
        var y = new Vector3(m.M21, m.M22, m.M23);
        var z = new Vector3(m.M31, m.M32, m.M33);
        var s = new Vector3(x.Length(), y.Length(), z.Length());
        if (s.X < 1e-12f || s.Y < 1e-12f || s.Z < 1e-12f)
            return (m.Translation, Vector3.Zero, Vector3.One);
        x /= s.X;
        y /= s.Y;
        z /= s.Z;
        if (Vector3.Dot(Vector3.Cross(x, y), z) < 0)
        {
            s.X = -s.X;
            x = -x;
        }
        // Column-vector rotation R = Mᵀ: R[i][j] = row j of M, component i.
        float m12 = z.Y;
        Vector3 e;
        const float eps = 1e-6f;
        if (m12 < 1 - eps)
        {
            if (m12 > -(1 - eps))
            {
                if (x.Y == 0 && y.X == 0 && z.X == 0 && x.Z == 0 && x.X == 1)
                    e = new Vector3(MathF.Atan2(-m12, y.Y), 0, 0); // pure X rotation: the simplest form
                else
                    e = new Vector3(MathF.Asin(-m12), MathF.Atan2(z.X, z.Z), MathF.Atan2(x.Y, y.Y));
            }
            else
            {
                e = new Vector3(MathF.PI * 0.5f, MathF.Atan2(y.X, x.X), 0);
            }
        }
        else
        {
            e = new Vector3(-MathF.PI * 0.5f, -MathF.Atan2(y.X, x.X), 0);
        }
        return (m.Translation, e * RadToDeg + Vector3.Zero, s); // + 0 turns −0 into 0
    }

    public static Matrix4x4 ToMatrix(this SceneObject o) => Compose(o.PositionV, o.RotationV, o.ScaleV);
}
