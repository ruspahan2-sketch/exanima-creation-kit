using Eck.Core.IO;

namespace Eck.Core.Formats.Rfc;

/// <summary>
/// RFC writer, the mirror of <see cref="RfcReader"/> (and of the game's exporter FUN_1001cbcb0 / FUN_1001cd320 /
/// FUN_1001cd990). For an unmodified <see cref="RfcFile"/> the output equals the original file byte for byte.
/// </summary>
public static class RfcWriter
{
    public static byte[] Write(RfcFile file)
    {
        var w = new ByteWriter(64 * 1024);
        w.U16(RfcChunkTypes.Magic);
        w.U16(file.Version);
        foreach (var chunk in file.Chunks)
        {
            switch (chunk)
            {
                case RfcRawTopChunk raw:
                    WriteRaw(w, raw.Chunk);
                    break;
                case RfcNodesChunk nodes:
                {
                    w.U32(RfcChunkTypes.Nodes);
                    int at = w.ReserveU32(), start = w.Position;
                    w.U32((uint)nodes.Nodes.Count);
                    foreach (var n in nodes.Nodes)
                        WriteNode(w, n, file.Version);
                    w.PatchU32(at, (uint)(w.Position - start));
                    break;
                }
                case RfcMaterialsChunk mats:
                {
                    w.U32(RfcChunkTypes.Materials);
                    int at = w.ReserveU32(), start = w.Position;
                    w.U32((uint)(mats.Children.Count + mats.ExtraCount));
                    foreach (var child in mats.Children)
                    {
                        if (child is RfcMaterial m)
                        {
                            w.U32(RfcChunkTypes.Material);
                            w.U32((uint)(Name16.Size + m.Record.Length));
                            w.Name16(m.Name);
                            w.Bytes(m.Record);
                        }
                        else
                        {
                            WriteRaw(w, (RfcRawChunk)child);
                        }
                    }
                    w.PatchU32(at, (uint)(w.Position - start));
                    break;
                }
                case RfcGridChunk grid:
                {
                    if (grid.Walls.Length != grid.CellCount || grid.Variants.Length != grid.CellCount || grid.Sets.Length != grid.CellCount)
                        throw new InvalidOperationException($"Сетка уровня {grid.Width}×{grid.Height}: длина массивов клеток не совпадает с размером");
                    w.U32(RfcChunkTypes.LevelGrid);
                    int at = w.ReserveU32(), start = w.Position;
                    w.U32((uint)grid.WallSets.Count);
                    foreach (var n in grid.WallSets)
                        w.Name16(n);
                    w.U32((uint)grid.FloorSets.Count);
                    foreach (var n in grid.FloorSets)
                        w.Name16(n);
                    w.U32((uint)grid.Width);
                    w.U32((uint)grid.Height);
                    w.U32(grid.Reserved);
                    w.U32(grid.Marker);
                    foreach (var a in new[] { grid.Walls, grid.Variants, grid.Sets })
                        foreach (uint v in a)
                            w.U32(v);
                    w.PatchU32(at, (uint)(w.Position - start));
                    break;
                }
                case RfcPlacementsChunk placements:
                {
                    w.U32(RfcChunkTypes.Placements);
                    int at = w.ReserveU32(), start = w.Position;
                    w.U32((uint)placements.Items.Count);
                    foreach (var p in placements.Items)
                        WritePlacement(w, p);
                    w.PatchU32(at, (uint)(w.Position - start));
                    break;
                }
                case RfcObjectDbChunk objectDb:
                {
                    w.U32(RfcChunkTypes.ObjectDb);
                    int at = w.ReserveU32(), start = w.Position;
                    foreach (var sub in objectDb.SubChunks)
                    {
                        if (sub.Type != RfcChunkTypes.ObjectInstances)
                        {
                            WriteRaw(w, sub);
                            continue;
                        }
                        w.U32(RfcChunkTypes.ObjectInstances);
                        int atList = w.ReserveU32(), startList = w.Position;
                        w.U32((uint)objectDb.Instances.Count);
                        foreach (var o in objectDb.Instances)
                            WriteInstance(w, o);
                        w.PatchU32(atList, (uint)(w.Position - startList));
                    }
                    w.PatchU32(at, (uint)(w.Position - start));
                    break;
                }
                default:
                    throw new InvalidOperationException($"Неизвестный тип блока {chunk.GetType().Name}");
            }
        }
        w.Bytes(file.Trailing);
        return w.ToArray();
    }

    private static void WriteNode(ByteWriter w, RfcNode n, ushort version)
    {
        w.U32(n.ChunkType);
        int at = w.ReserveU32(), start = w.Position;
        w.Name16(n.Name);
        w.U32(n.Flags1);
        w.U32(n.Flags2);
        w.U32(n.Ref);
        w.U32(n.Parent);
        w.F32(n.Matrix);
        w.F32(n.BoundsHalf.X);
        w.F32(n.BoundsHalf.Y);
        w.F32(n.BoundsHalf.Z);
        w.F32(n.BoundsCenter.X);
        w.F32(n.BoundsCenter.Y);
        w.F32(n.BoundsCenter.Z);
        w.F32(n.Radius);
        w.U32(n.Unknown190);
        if (n.Mesh != null)
            WriteMesh(w, n.Mesh, version);
        else
            w.Bytes(n.TypeData);
        foreach (var s in n.SubChunks)
            WriteRaw(w, s);
        w.PatchU32(at, (uint)(w.Position - start));
    }

    private static void WriteMesh(ByteWriter w, RfcMesh m, ushort version)
    {
        if (version > RfcChunkTypes.VersionOld)
            w.U32(m.Flags);
        w.I32(m.Streams.Count - 1);
        foreach (var s in m.Streams)
        {
            int expected = RfcStream.ElementSize(s.Format) * s.Count;
            if (s.Data.Length != expected)
                throw new InvalidOperationException($"Поток {s.Id:X}: {s.Data.Length} байт, ожидалось {expected}");
            w.U32(s.Id);
            w.U32(s.Format);
            w.I32(s.Count - 1);
            w.Bytes(s.Data);
        }
        bool wide = m.WideIndices;
        w.U32(RfcChunkTypes.MeshIndices);
        int atC0 = w.ReserveU32(), startC0 = w.Position;
        w.U32(m.IndicesUnknown0);
        w.I32(m.VertexCount - 1);
        w.I32(m.Groups.Count - 1);
        foreach (var g in m.Groups)
        {
            w.U32(g.Unknown0);
            w.I32(g.FirstVertex);
            w.I32(g.LastVertex);
            w.Name16(g.Material);
        }
        w.I32(m.Lists.Count - 1);
        foreach (var l in m.Lists)
        {
            if (l.Indices.Length != m.VertexCount)
                throw new InvalidOperationException($"Список {l.Id:X}: {l.Indices.Length} индексов при {m.VertexCount} вершинах");
            w.U32(l.Id);
            WriteIndices(w, l.Indices, wide);
        }
        if (m.HasTriangles)
        {
            if (m.Triangles.Length % 3 != 0)
                throw new InvalidOperationException("Число индексов треугольников не кратно 3");
            w.U32(RfcChunkTypes.MeshTriangles);
            int atC1 = w.ReserveU32(), startC1 = w.Position;
            w.U32(m.TrianglesUnknown0);
            w.I32(m.TriangleCount - 1);
            WriteIndices(w, m.Triangles, wide);
            foreach (var g in m.Groups)
            {
                w.I32(g.FirstTriangle);
                w.I32(g.LastTriangle);
            }
            foreach (var s in m.TriangleSubChunks)
                WriteRaw(w, s);
            w.PatchU32(atC1, (uint)(w.Position - startC1));
        }
        w.PatchU32(atC0, (uint)(w.Position - startC0));
    }

    private static void WriteIndices(ByteWriter w, int[] indices, bool wide)
    {
        foreach (var i in indices)
        {
            if (wide)
                w.U32((uint)i);
            else
                w.U16(checked((ushort)i));
        }
    }

    private static void WritePlacement(ByteWriter w, RfcPlacement p)
    {
        if (p.Matrix.Length != 12)
            throw new InvalidOperationException($"Матрица объекта «{p.Name}» должна иметь 12 чисел");
        w.U32(RfcChunkTypes.Placements2);
        int at = w.ReserveU32(), start = w.Position;
        w.U32(p.Flags);
        w.Name16(p.Name);
        w.F32(p.Matrix);
        w.U32(p.Unknown68);
        w.U32(p.Unknown72);
        foreach (var sub in p.SubChunks)
            WriteRaw(w, sub);
        w.PatchU32(at, (uint)(w.Position - start));
    }

    private static void WriteInstance(ByteWriter w, RfcObjectInstance o)
    {
        if (o.Matrix.Length != 12)
            throw new InvalidOperationException($"Матрица объекта базы {o} должна иметь 12 чисел");
        w.U32(RfcChunkTypes.ObjectInstance);
        int at = w.ReserveU32(), start = w.Position;
        w.U32(o.Ref);
        w.U32(o.Variant);
        w.U32(o.Flags);
        w.F32(o.Matrix);
        w.U32(o.Key);
        w.U32(o.Field190);
        foreach (var sub in o.SubChunks)
            WriteRaw(w, sub);
        w.PatchU32(at, (uint)(w.Position - start));
    }

    private static void WriteRaw(ByteWriter w, RfcRawChunk c)
    {
        w.U32(c.Type);
        w.U32((uint)c.Data.Length);
        w.Bytes(c.Data);
    }
}
