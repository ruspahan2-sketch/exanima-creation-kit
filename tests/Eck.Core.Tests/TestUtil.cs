using System.Buffers.Binary;
using System.Numerics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Game;
using Eck.Core.IO;

namespace Eck.Core.Tests;

/// <summary>Temp folder per test, removed afterwards.</summary>
public sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "eck-tests", Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string Sub(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try { Directory.Delete(Path, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

/// <summary>The installed game for real-data tests (skipped when absent). ECK_GAME_DIR overrides the Steam search.</summary>
public static class RealGame
{
    private static readonly Lazy<GameInstall?> Install = new(() =>
    {
        var dir = Environment.GetEnvironmentVariable("ECK_GAME_DIR") ?? SteamLocator.FindGameDirectories().FirstOrDefault();
        return dir == null ? null : GameInstall.TryOpen(dir, out _);
    });

    public static GameInstall Require()
    {
        Skip.If(Install.Value == null, "Exanima не установлена — тест на данных игры пропущен");
        return Install.Value!;
    }
}

/// <summary>Builds small synthetic RFC content.</summary>
public static class Synth
{
    public static byte[] MaterialRecord(string texture, uint kind = RfcMaterialLayer.KindDiffuse)
    {
        var rec = new byte[RfcMaterial.HeaderSize + RfcMaterial.LayerSize];
        var layer = rec.AsSpan(RfcMaterial.HeaderSize);
        BinaryPrimitives.WriteUInt32LittleEndian(layer, kind);
        BinaryPrimitives.WriteUInt32LittleEndian(layer[4..], RfcMaterial.LayerSize);
        BinaryPrimitives.WriteSingleLittleEndian(layer[16..], 1f);
        BinaryPrimitives.WriteSingleLittleEndian(layer[28..], 1f);
        BinaryPrimitives.WriteUInt32LittleEndian(layer[32..], 0x30);
        Name16.From(texture).Raw.CopyTo(layer[40..]);
        return rec;
    }

    /// <summary>Unit cube (−1..1) as one mesh node, CCW outward faces, shared corner vertices.</summary>
    public static RfcFile Cube(string material = "testmat", Vector3? offset = null, uint parent = 0, string name = "Cube")
    {
        var p = new[]
        {
            new Vector3(-1, -1, -1), new Vector3(1, -1, -1), new Vector3(1, 1, -1), new Vector3(-1, 1, -1),
            new Vector3(-1, -1, 1), new Vector3(1, -1, 1), new Vector3(1, 1, 1), new Vector3(-1, 1, 1),
        };
        // CCW when seen from outside (right-handed).
        int[] tris =
        [
            0, 2, 1, 0, 3, 2, // -Z
            4, 5, 6, 4, 6, 7, // +Z
            0, 1, 5, 0, 5, 4, // -Y
            3, 7, 6, 3, 6, 2, // +Y
            0, 4, 7, 0, 7, 3, // -X
            1, 2, 6, 1, 6, 5, // +X
        ];
        var mesh = new RfcMesh { VertexCount = 8, HasTriangles = true, Triangles = tris };
        var pos = new byte[8 * 12];
        var uv = new byte[8 * 8];
        for (int i = 0; i < 8; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(pos.AsSpan(i * 12), p[i].X);
            BinaryPrimitives.WriteSingleLittleEndian(pos.AsSpan(i * 12 + 4), p[i].Y);
            BinaryPrimitives.WriteSingleLittleEndian(pos.AsSpan(i * 12 + 8), p[i].Z);
            BinaryPrimitives.WriteSingleLittleEndian(uv.AsSpan(i * 8), (p[i].X + 1) / 2);
            BinaryPrimitives.WriteSingleLittleEndian(uv.AsSpan(i * 8 + 4), (p[i].Y + 1) / 2);
        }
        mesh.Streams.Add(new RfcStream { Id = 1, Format = 0x00F30001, Count = 8, Data = pos });
        mesh.Streams.Add(new RfcStream { Id = 0x10, Format = 0x00F20010, Count = 8, Data = uv });
        foreach (uint id in new uint[] { 1, 0x10, 2 })
            mesh.Lists.Add(new RfcIndexList { Id = id, Indices = Enumerable.Range(0, 8).ToArray() });
        mesh.Groups.Add(new RfcMeshGroup { FirstVertex = 0, LastVertex = 7, FirstTriangle = 0, LastTriangle = 11, Material = Name16.From(material) });
        var o = offset ?? Vector3.Zero;
        var node = new RfcNode
        {
            ChunkType = RfcChunkTypes.NodeMesh,
            Name = Name16.From(name),
            Flags1 = 0x89,
            Flags2 = 0x00201000,
            Parent = parent,
            Matrix = [1, 0, 0, 0, 1, 0, 0, 0, 1, o.X, o.Y, o.Z],
            BoundsHalf = Vector3.One,
            Radius = 1.732f,
            Mesh = mesh,
        };
        var file = new RfcFile();
        var mats = new RfcMaterialsChunk();
        mats.Children.Add(new RfcMaterial(Name16.From(material), MaterialRecord("Test01D.rfi")));
        file.Chunks.Add(mats);
        var nodes = new RfcNodesChunk();
        nodes.Nodes.Add(node);
        file.Chunks.Add(nodes);
        return file;
    }
}
