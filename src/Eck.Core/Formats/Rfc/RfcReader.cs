using System.Buffers.Binary;
using Eck.Core.IO;

namespace Eck.Core.Formats.Rfc;

/// <summary>
/// RFC reader built from the game's own reader (FUN_1001c8690 nodes, FUN_1001c90f0 meshes).
/// Counts stored as "count − 1" are read as signed high indices (−1 = empty), as Free Pascal loops do.
/// </summary>
public static class RfcReader
{
    public static bool LooksLikeRfc(ReadOnlySpan<byte> head) =>
        head.Length >= 4 && BinaryPrimitives.ReadUInt16LittleEndian(head) == RfcChunkTypes.Magic;

    /// <summary>Types of the top-level chunks, without parsing them (stops at the first chunk that does not fit).</summary>
    public static List<uint> ScanTopChunks(ReadOnlySpan<byte> data)
    {
        var types = new List<uint>();
        if (!LooksLikeRfc(data))
            return types;
        int pos = 4;
        while (pos + 8 <= data.Length)
        {
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(data[pos..]);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(data[(pos + 4)..]);
            if (size > data.Length - pos - 8)
                break;
            types.Add(type);
            pos += 8 + (int)size;
        }
        return types;
    }

    public static RfcFile Parse(ReadOnlySpan<byte> data)
    {
        var r = new SpanReader(data);
        if (r.U16() != RfcChunkTypes.Magic)
            throw new EckFormatException("Не файл RFC (нет сигнатуры 0xAFCF)", 0);
        var file = new RfcFile { Version = r.U16() };
        while (r.Remaining >= 8)
        {
            uint type = r.U32();
            int size = r.Count(r.U32(), 1, "размер блока");
            int start = r.Position, end = start + size;
            switch (type)
            {
                case RfcChunkTypes.Nodes:
                    file.Chunks.Add(ParseNodes(data[..end], start, file.Version));
                    break;
                case RfcChunkTypes.Materials:
                    file.Chunks.Add(ParseMaterials(data[..end], start));
                    break;
                case RfcChunkTypes.Placements when TryParsePlacements(data[start..end], out var placements):
                    file.Chunks.Add(placements);
                    break;
                case RfcChunkTypes.LevelGrid when TryParseGrid(data[start..end], out var grid):
                    file.Chunks.Add(grid);
                    break;
                // the instance layout differs in older versions (variant at the end in 0x3D22, none in 0x3D21);
                // every level of the game is 0x3D23 — other versions stay raw
                case RfcChunkTypes.ObjectDb when file.Version == RfcChunkTypes.VersionCurrent && TryParseObjectDb(data[start..end], out var objectDb):
                    file.Chunks.Add(objectDb);
                    break;
                default:
                    file.Chunks.Add(new RfcRawTopChunk(new RfcRawChunk(type, data.Slice(start, size).ToArray())));
                    break;
            }
            r.Position = end;
        }
        file.Trailing = r.Bytes(r.Remaining).ToArray();
        return file;
    }

    private static RfcNodesChunk ParseNodes(ReadOnlySpan<byte> data, int start, ushort version)
    {
        var r = new SpanReader(data, start);
        var chunk = new RfcNodesChunk();
        int count = r.Count(r.U32(), 8, "число узлов");
        for (int i = 0; i < count; i++)
        {
            uint type = r.U32();
            int size = r.Count(r.U32(), 1, "размер узла");
            int nodeStart = r.Position, nodeEnd = nodeStart + size;
            chunk.Nodes.Add(ParseNode(data[..nodeEnd], nodeStart, type, version));
            r.Position = nodeEnd;
        }
        if (r.Remaining != 0)
            throw new EckFormatException($"Лишние байты после узлов: {r.Remaining}", r.Position);
        return chunk;
    }

    private static RfcNode ParseNode(ReadOnlySpan<byte> data, int start, uint type, ushort version)
    {
        var r = new SpanReader(data, start);
        var n = new RfcNode
        {
            ChunkType = type,
            Name = r.Name16(),
            Flags1 = r.U32(),
            Flags2 = r.U32(),
            Ref = r.U32(),
            Parent = r.U32(),
        };
        r.F32(n.Matrix);
        n.BoundsHalf = new(r.F32(), r.F32(), r.F32());
        n.BoundsCenter = new(r.F32(), r.F32(), r.F32());
        n.Radius = r.F32();
        n.Unknown190 = r.U32();
        if (n.Ref == 0)
        {
            if (type == RfcChunkTypes.NodeMesh)
            {
                n.Mesh = ParseMesh(ref r, version);
            }
            else
            {
                int typeStart = r.Position;
                switch (type)
                {
                    case RfcChunkTypes.NodeLight:
                        uint fl = r.U32();
                        r.Skip(12 + 4 + 4 * 5);
                        if ((n.Flags2 & 0x300) == 0x200)
                            r.Skip(8);
                        if ((fl & 0x30000) != 0)
                            r.Skip(16);
                        break;
                    case RfcChunkTypes.Node08:
                        r.Skip(8);
                        break;
                    case RfcChunkTypes.Node0C:
                        r.Skip(32);
                        break;
                }
                n.TypeData = data[typeStart..r.Position].ToArray();
            }
        }
        while (r.Remaining > 0)
            n.SubChunks.Add(ReadRaw(ref r));
        return n;
    }

    private static RfcMesh ParseMesh(ref SpanReader r, ushort version)
    {
        var m = new RfcMesh();
        if (version > RfcChunkTypes.VersionOld)
            m.Flags = r.U32();
        int nStreams = HighCount(ref r, 12, "число потоков");
        for (int i = 0; i < nStreams; i++)
        {
            var s = new RfcStream { Id = r.U32(), Format = r.U32() };
            s.Count = HighCount(ref r, 0, "число элементов потока");
            int bytes = checked(RfcStream.ElementSize(s.Format) * s.Count);
            s.Data = r.Bytes(bytes).ToArray();
            m.Streams.Add(s);
        }
        Expect(ref r, RfcChunkTypes.MeshIndices, out int endC0);
        m.IndicesUnknown0 = r.U32();
        m.VertexCount = HighCount(ref r, 0, "число вершин");
        int nGroups = HighCount(ref r, 28, "число групп материалов");
        for (int i = 0; i < nGroups; i++)
        {
            m.Groups.Add(new RfcMeshGroup
            {
                Unknown0 = r.U32(),
                FirstVertex = r.I32(),
                LastVertex = r.I32(),
                Material = r.Name16(),
            });
        }
        bool wide = m.WideIndices;
        int nLists = HighCount(ref r, 4, "число списков индексов");
        for (int i = 0; i < nLists; i++)
            m.Lists.Add(new RfcIndexList { Id = r.U32(), Indices = ReadIndices(ref r, m.VertexCount, wide) });
        if (r.Position < endC0)
        {
            Expect(ref r, RfcChunkTypes.MeshTriangles, out int endC1);
            m.HasTriangles = true;
            m.TrianglesUnknown0 = r.U32();
            int nTris = HighCount(ref r, wide ? 12 : 6, "число треугольников");
            m.Triangles = ReadIndices(ref r, checked(nTris * 3), wide);
            foreach (var g in m.Groups)
            {
                g.FirstTriangle = r.I32();
                g.LastTriangle = r.I32();
            }
            while (r.Position < endC1)
                m.TriangleSubChunks.Add(ReadRaw(ref r));
            if (r.Position != endC1)
                throw new EckFormatException("Блок треугольников 0x3DC1 не совпал по размеру", r.Position);
        }
        if (r.Position != endC0)
            throw new EckFormatException("Блок индексов 0x3DC0 не совпал по размеру", r.Position);
        return m;
    }

    private static RfcMaterialsChunk ParseMaterials(ReadOnlySpan<byte> data, int start)
    {
        var r = new SpanReader(data, start);
        var chunk = new RfcMaterialsChunk();
        uint count = r.U32();
        for (uint i = 0; i < count && r.Remaining > 0; i++)
        {
            var raw = ReadRaw(ref r);
            if (raw.Type == RfcChunkTypes.Material && raw.Data.Length >= Name16.Size + RfcMaterial.HeaderSize)
            {
                try
                {
                    var name = Name16.FromRaw(raw.Data.AsSpan(0, Name16.Size));
                    chunk.Children.Add(new RfcMaterial(name, raw.Data[Name16.Size..]));
                    continue;
                }
                catch (EckFormatException)
                {
                    // unusual record: keep raw, the file still round-trips
                }
            }
            chunk.Children.Add(raw);
        }
        if (count > chunk.Children.Count)
        {
            if (count - chunk.Children.Count > 16)
                throw new EckFormatException($"Неверное число материалов: {count}", start);
            chunk.ExtraCount = (int)(count - chunk.Children.Count);
        }
        if (r.Remaining != 0)
            throw new EckFormatException($"Лишние байты после материалов: {r.Remaining}", r.Position);
        return chunk;
    }

    /// <summary>
    /// Parses chunk 0x3DE10000. Returns false on anything unexpected (count, record type or size, sub-chunks not
    /// filling the record) — the caller then keeps the chunk raw, so such a file still round-trips.
    /// </summary>
    private static bool TryParsePlacements(ReadOnlySpan<byte> payload, out RfcPlacementsChunk chunk)
    {
        chunk = new RfcPlacementsChunk();
        if (payload.Length < 4)
            return false;
        var r = new SpanReader(payload);
        uint count = r.U32();
        if ((long)count * (8 + RfcPlacement.Size) > r.Remaining)
            return false;
        for (uint i = 0; i < count; i++)
        {
            if (r.Remaining < 8)
                return false;
            uint type = r.U32();
            uint size = r.U32();
            if (type != RfcChunkTypes.Placements2 || size < RfcPlacement.Size || size > r.Remaining)
                return false;
            int end = r.Position + (int)size;
            var p = new RfcPlacement { Flags = r.U32(), Name = r.Name16() };
            r.F32(p.Matrix);
            p.Unknown68 = r.U32();
            p.Unknown72 = r.U32();
            while (r.Position < end)
            {
                if (end - r.Position < 8)
                    return false;
                uint subType = r.U32();
                uint subSize = r.U32();
                if (subSize > end - r.Position)
                    return false;
                p.SubChunks.Add(new RfcRawChunk(subType, r.Bytes((int)subSize).ToArray()));
            }
            chunk.Items.Add(p);
        }
        return r.Remaining == 0;
    }

    /// <summary>
    /// Level grid 0x3DED. Returns false unless the sizes add up exactly (the caller then keeps the chunk raw).
    /// </summary>
    private static bool TryParseGrid(ReadOnlySpan<byte> payload, out RfcGridChunk grid)
    {
        grid = new RfcGridChunk();
        var r = new SpanReader(payload);
        if (r.Remaining < 4)
            return false;
        uint n = r.U32();
        if (n > 64 || n * 16L + 4 > r.Remaining)
            return false;
        for (uint i = 0; i < n; i++)
            grid.WallSets.Add(r.Name16());
        uint m = r.U32();
        if (m > 64 || m * 16L + 16 > r.Remaining)
            return false;
        for (uint i = 0; i < m; i++)
            grid.FloorSets.Add(r.Name16());
        uint w = r.U32(), h = r.U32();
        grid.Reserved = r.U32();
        grid.Marker = r.U32();
        if (w == 0 || h == 0 || w > 4096 || h > 4096 || (long)w * h * 12 != r.Remaining)
            return false;
        grid.Width = (int)w;
        grid.Height = (int)h;
        grid.Walls = ReadU32s(ref r, grid.CellCount);
        grid.Variants = ReadU32s(ref r, grid.CellCount);
        grid.Sets = ReadU32s(ref r, grid.CellCount);
        return true;
    }

    /// <summary>
    /// Level object database 0xDBC0 (version 0x3D23 layout). Templates and strings are kept raw; the instances are
    /// parsed. Returns false on anything unexpected (the caller then keeps the whole chunk raw).
    /// </summary>
    private static bool TryParseObjectDb(ReadOnlySpan<byte> payload, out RfcObjectDbChunk chunk)
    {
        chunk = new RfcObjectDbChunk();
        var r = new SpanReader(payload);
        bool instances = false;
        while (r.Remaining > 0)
        {
            if (r.Remaining < 8)
                return false;
            uint type = r.U32();
            uint size = r.U32();
            if (size > r.Remaining)
                return false;
            var body = r.Bytes((int)size);
            if (type == RfcChunkTypes.ObjectInstances)
            {
                if (instances || !TryParseInstances(body, chunk.Instances))
                    return false;
                instances = true;
                chunk.SubChunks.Add(new RfcRawChunk(type, []));
            }
            else
            {
                chunk.SubChunks.Add(new RfcRawChunk(type, body.ToArray()));
            }
        }
        return true;
    }

    private static bool TryParseInstances(ReadOnlySpan<byte> payload, List<RfcObjectInstance> list)
    {
        if (payload.Length < 4)
            return false;
        var r = new SpanReader(payload);
        uint count = r.U32();
        if ((long)count * (8 + RfcObjectInstance.Size) > r.Remaining)
            return false;
        for (uint i = 0; i < count; i++)
        {
            if (r.Remaining < 8)
                return false;
            uint type = r.U32();
            uint size = r.U32();
            if (type != RfcChunkTypes.ObjectInstance || size < RfcObjectInstance.Size || size > r.Remaining)
                return false;
            int end = r.Position + (int)size;
            var o = new RfcObjectInstance { Ref = r.U32(), Variant = r.U32(), Flags = r.U32() };
            r.F32(o.Matrix);
            o.Key = r.U32();
            o.Field190 = r.U32();
            while (r.Position < end)
            {
                if (end - r.Position < 8)
                    return false;
                uint subType = r.U32();
                uint subSize = r.U32();
                if (subSize > end - r.Position)
                    return false;
                o.SubChunks.Add(new RfcRawChunk(subType, r.Bytes((int)subSize).ToArray()));
            }
            list.Add(o);
        }
        return r.Remaining == 0;
    }

    private static uint[] ReadU32s(ref SpanReader r, int count)
    {
        var a = new uint[count];
        for (int i = 0; i < count; i++)
            a[i] = r.U32();
        return a;
    }

    private static RfcRawChunk ReadRaw(ref SpanReader r)
    {
        uint type = r.U32();
        int size = r.Count(r.U32(), 1, "размер подблока");
        return new RfcRawChunk(type, r.Bytes(size).ToArray());
    }

    private static void Expect(ref SpanReader r, uint type, out int end)
    {
        int at = r.Position;
        uint t = r.U32();
        if (t != type)
            throw new EckFormatException($"Ожидался блок 0x{type:X}, найден 0x{t:X}", at);
        int size = r.Count(r.U32(), 1, "размер блока");
        end = r.Position + size;
    }

    /// <summary>Reads a stored "count − 1" (signed; −1 means empty).</summary>
    private static int HighCount(ref SpanReader r, int minBytesEach, string what)
    {
        int at = r.Position;
        int high = r.I32();
        if (high < -1)
            throw new EckFormatException($"Неверное значение «{what}»: {high}", at);
        int count = high + 1;
        if ((long)count * minBytesEach > r.Remaining)
            throw new EckFormatException($"Неверное значение «{what}»: {count}", at);
        return count;
    }

    private static int[] ReadIndices(ref SpanReader r, int count, bool wide)
    {
        var bytes = r.Bytes(checked(count * (wide ? 4 : 2)));
        var result = new int[count];
        if (wide)
        {
            for (int i = 0; i < count; i++)
                result[i] = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes[(i * 4)..]);
        }
        else
        {
            for (int i = 0; i < count; i++)
                result[i] = BinaryPrimitives.ReadUInt16LittleEndian(bytes[(i * 2)..]);
        }
        return result;
    }
}
