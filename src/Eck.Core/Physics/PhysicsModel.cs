using System.Numerics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Models;

namespace Eck.Core.Physics;

/// <summary>A node of a model with a physics body.</summary>
/// <param name="Index">Its number among the model's bodies (file order).</param>
/// <param name="NodeIndex">Its index in <see cref="RfcFile.Nodes"/>.</param>
/// <param name="NodeToModel">Node coordinates → model coordinates (as the model's meshes are placed).</param>
/// <param name="Offset">Where the body's bytes start in the file; -1 — not found one-to-one (then it is not editable).</param>
public sealed record PhysicsPart(int Index, int NodeIndex, string NodeName, Matrix4x4 NodeToModel, PhysicsBody Body, int Offset)
{
    /// <summary>The axes of what the body hangs on, from where the node is → model coordinates: the links' points B and slides are in them.</summary>
    public Matrix4x4 SupportToModel { get; init; } = Matrix4x4.Identity;

    public Vector3 ToModel(Vector3 p) => Vector3.Transform(p, NodeToModel);

    /// <summary>A link's point B in the model.</summary>
    public Vector3 Support(Vector3 b) => Vector3.Transform(b, SupportToModel);

    /// <summary>How far (degrees) a rope of <paramref name="length"/> lets the body turn round its hinge to either side of where the model has it; null — it has no hinge.</summary>
    public float? Swing(BodyLink rope, float length)
    {
        var pins = Body.Links.Where(l => l.IsPin).Select(l => Support(l.B)).ToList();
        if (pins.Count == 0 || !rope.IsRope)
            return null;
        var axis = pins.Count > 1 && Vector3.Distance(pins[0], pins[^1]) > 1 ? Vector3.Normalize(pins[^1] - pins[0]) : Vector3.UnitY;
        var arm = ToModel(rope.A) - pins[0];
        float r = (arm - Vector3.Dot(arm, axis) * axis).Length();
        return r < 1 ? null : length >= 2 * r ? 180 : 2 * MathF.Asin(length / (2 * r)) * 180 / MathF.PI;
    }
}

/// <summary>A surface material stored in the model and its physical material code.</summary>
/// <param name="Offset">Where the code's 4 bytes are in the file; -1 — not found one-to-one.</param>
public sealed record PhysicsMaterialSlot(int Index, string Name, string Code, int Offset)
{
    public PhysicsMaterialInfo Info => PhysicsMaterials.Of(Code);
}

/// <summary>
/// The physics of one model file: its bodies (with the node matrices the meshes use) and its surface materials'
/// physical codes, each with its place in the file so a change patches only those bytes.
/// </summary>
public sealed class PhysicsModel
{
    private PhysicsModel(byte[] file) => File = file;

    public byte[] File { get; }
    public List<PhysicsPart> Parts { get; } = new();
    public List<PhysicsMaterialSlot> Materials { get; } = new();

    public bool HasBody => Parts.Count > 0;
    public float TotalMass => Parts.Sum(p => float.IsFinite(p.Body.Mass) ? p.Body.Mass : 0);

    /// <summary>The code most of the model's materials carry ("" — none carries one).</summary>
    public string MainCode =>
        Materials.Where(m => m.Code.Length > 0).GroupBy(m => PhysicsMaterials.Normalize(m.Code))
            .OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault() ?? "";

    /// <summary>Reads a model file. <paramref name="objectSpace"/> — node matrices as a level placement shows the model (as the editor's views do).</summary>
    public static PhysicsModel Read(byte[] file, bool objectSpace = true) => Read(file, RfcReader.Parse(file), objectSpace);

    public static PhysicsModel Read(byte[] file, RfcFile rfc, bool objectSpace = true)
    {
        var model = new PhysicsModel(file);
        var nodes = rfc.Nodes.ToList();
        var matrices = ModelBuilder.NodeMatrices(rfc, objectSpace);
        var bodies = new List<(int Node, byte[] Data, PhysicsBody Body)>();
        for (int i = 0; i < nodes.Count; i++)
        {
            foreach (var sc in nodes[i].SubChunks.Where(s => s.Type == PhysicsBody.ChunkType))
            {
                try
                {
                    bodies.Add((i, sc.Data, PhysicsBody.Parse(sc.Data)));
                }
                catch (IO.EckFormatException)
                {
                    // a body the kit cannot read is left out (none in the game's files)
                }
            }
        }
        var bodyBlocks = bodies.Select(b => b.Data).ToList();
        // the axes of the file itself, as the model is placed: those of a node without a parent
        var outside = matrices.Length > 0 && nodes.FindIndex(n => n.Parent == 0) is >= 0 and var root && Matrix4x4.Invert(nodes[root].LocalMatrix, out var back) && objectSpace ? back : Matrix4x4.Identity;
        for (int k = 0; k < bodies.Count; k++)
        {
            var (i, data, body) = bodies[k];
            var place = i < matrices.Length ? matrices[i] : Matrix4x4.Identity;
            int parent = (int)nodes[i].Parent - 1;
            var support = parent >= 0 && parent < matrices.Length ? matrices[parent] : outside;
            support.Translation = place.Translation;
            var turn = nodes[i].LocalMatrix;
            turn.Translation = Vector3.Zero;
            body.Turn = turn;
            model.Parts.Add(new PhysicsPart(k, i, nodes[i].Name.Text, place, body, Locate(file, bodyBlocks, k)) { SupportToModel = support });
        }
        var materials = rfc.Chunks.OfType<RfcMaterialsChunk>().SelectMany(c => c.Children.OfType<RfcMaterial>()).ToList();
        var records = materials.Select(m => m.Record).ToList();
        for (int k = 0; k < materials.Count; k++)
        {
            var m = materials[k];
            int offset = m.Record.Length >= PhysicsMaterials.CodeOffset + PhysicsMaterials.CodeLength ? Locate(file, records, k) : -1;
            model.Materials.Add(new PhysicsMaterialSlot(k, m.Name.Text, PhysicsMaterials.CodeOf(m), offset >= 0 ? offset + PhysicsMaterials.CodeOffset : -1));
        }
        return model;
    }

    /// <summary>
    /// The place of block <paramref name="index"/> in the file: its k-th occurrence, k = how many equal blocks come
    /// before it. -1 when the file holds the block a different number of times than the list has it (not one-to-one).
    /// </summary>
    private static int Locate(byte[] file, List<byte[]> blocks, int index)
    {
        var block = blocks[index];
        if (block.Length < 16)
            return -1;
        int k = 0, total = 0;
        for (int j = 0; j < blocks.Count; j++)
        {
            if (!blocks[j].AsSpan().SequenceEqual(block))
                continue;
            total++;
            if (j < index)
                k++;
        }
        int found = -1, at = 0, seen = 0;
        while (at <= file.Length - block.Length)
        {
            int i = file.AsSpan(at).IndexOf(block);
            if (i < 0)
                break;
            if (seen == k)
                found = at + i;
            seen++;
            at += i + 1;
        }
        return seen == total ? found : -1;
    }

    /// <summary>
    /// The file with the given bodies and material codes written in (only their bytes change). A part or slot that is
    /// not editable (offset −1) throws.
    /// </summary>
    public byte[] Patch(IEnumerable<(int Part, PhysicsBody Body)> bodies, IEnumerable<(int Slot, string Code)> codes)
    {
        var data = (byte[])File.Clone();
        foreach (var (index, body) in bodies)
        {
            var part = Parts[index];
            if (part.Offset < 0)
                throw new InvalidOperationException($"Тело узла «{part.NodeName}» не найдено в файле однозначно — его не изменить");
            var bytes = body.ToBytes();
            if (bytes.Length != part.Body.Original.Length)
                throw new InvalidOperationException($"Тело узла «{part.NodeName}»: размер изменился");
            bytes.CopyTo(data, part.Offset);
        }
        foreach (var (index, code) in codes)
        {
            var slot = Materials[index];
            if (slot.Offset < 0)
                throw new InvalidOperationException($"Материал «{slot.Name}» не найден в файле однозначно — его не изменить");
            PhysicsMaterials.Bytes(code).CopyTo(data, slot.Offset);
        }
        return data;
    }
}
