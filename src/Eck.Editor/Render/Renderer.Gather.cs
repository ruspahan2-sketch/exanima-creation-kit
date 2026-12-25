using System.Numerics;
using System.Runtime.InteropServices;
using Silk.NET.OpenGL;

namespace Eck.Editor.Render;

/// <summary>
/// What goes to the card in a frame, and in how many calls (0.9.76, the user's point 70). The island has 22 000 things and 3 600 tiles of ground: put together anew for every frame, with a buffer and a dozen
/// settings for each of ten thousand calls, a frame of it took half a second. Now:
/// the things are kept by what they are drawn with, and only one that is new in the list is looked up; where they stand goes to the card once for a whole pass; the models lie side by side in a few large buffers
/// (<see cref="Shelf"/>), so that all that is made of one material goes with one call, and all that throws a shadow with one or two; what would be a dot, or lies behind the end of the haze, stays away,
/// and grass thins out with the distance, as in the game (eck_hide.c); what is small on the screen is drawn from a simpler copy (<see cref="Coarse"/>).
/// </summary>
public sealed partial class Renderer
{
    /// <summary>The things of a world by what they are drawn with, from frame to frame.</summary>
    private sealed class Gathering
    {
        public sealed class Group(CpuModel model, int part, CpuMaterial? floor, CpuMaterial? own)
        {
            public readonly CpuModel Model = model;
            public readonly int Part = part;
            public readonly CpuMaterial? Floor = floor, Own = own;
            /// <summary>What it draws: surfaces of the whole model or of its part, and the number of the part of each among those drawn.</summary>
            public readonly (int Part, CpuSurface Surface)[] Surfaces = (part >= 0 ? model.Parts.Skip(part).Take(1) : model.Parts).SelectMany((p, i) => p.Surfaces.Select(s => (i, s))).ToArray();
            /// <summary>Where the parts are in the model; null — nowhere but at its middle.</summary>
            public readonly Matrix4x4[]? Places = (part >= 0 ? model.Parts.Skip(part).Take(1) : model.Parts).ToList() is var parts && parts.Exists(p => !p.Transform.IsIdentity) ? parts.Select(p => p.Transform).ToArray() : null;
            /// <summary>A picture of its materials is painted by the card (a garment, a weapon).</summary>
            public readonly bool Painted = own?.Albedo?.Paint != null || model.Materials.Any(m => m.Albedo?.Paint != null);
            public readonly bool Hair = (part >= 0 ? model.Parts.Skip(part).Take(1) : model.Parts).Any(p => p.Surfaces.Any(s => s.Material.Hair));

            public GpuModel? Gpu;
            /// <summary>Its simpler copies, and where their indices are on its shelf.</summary>
            public Coarse? Simple;
            public int SimpleAt;
            /// <summary>There are none, or nobody has to ask any more.</summary>
            public bool Whole = model.Plants || model.IsWater;
            public bool Asks;

            /// <summary>Of the pass that is being drawn: its things, by how simple a copy is good enough for each.</summary>
            public readonly List<RenderItem>[] Things = Enumerable.Range(0, Coarse.Levels + 1).Select(_ => new List<RenderItem>(0)).ToArray();
            public int Count;
            /// <summary>The first of them among the places of the pass (<see cref="Place"/>).</summary>
            public int First;

            public RenderItem Any
            {
                get
                {
                    foreach (var level in Things)
                        if (level.Count > 0)
                            return level[0];
                    throw new InvalidOperationException("nothing of it is drawn");
                }
            }
        }

        private struct Known
        {
            public RenderItem? Item;
            public CpuMaterial? Own;
            public Group Group;
            public int Layer;
        }

        private readonly Dictionary<(CpuModel, int, CpuMaterial?, CpuMaterial?), Group> _groups = [];
        private readonly Dictionary<string, int> _layers = new(StringComparer.Ordinal);
        private readonly List<string> _names = [];
        private readonly List<Group> _used = [];
        private Known[] _known = [];
        private bool[] _shown = [];
        private int _count;

        /// <summary>Everything is drawn as it is in the files.</summary>
        public bool Plain { get; init; }

        /// <summary>The groups whose models are not on the card yet.</summary>
        public List<Group> Waiting { get; private set; } = [];
        /// <summary>The groups with small things on the screen and no simpler copy yet.</summary>
        public List<Group> Wanting { get; private set; } = [];
        /// <summary>The things with pictures the card paints.</summary>
        public List<RenderItem> Painted { get; } = [];

        /// <summary>
        /// The things of a pass, in groups; the list is good until it is asked again (<see cref="Learn"/> goes before). <paramref name="level"/> — how simple a copy is good enough for a thing (<see cref="Coarse"/>);
        /// −1 — it is not drawn.
        /// </summary>
        public List<Group> Of(RenderWorld world, Func<RenderItem, int> level)
        {
            foreach (var g in _used)
            {
                foreach (var things in g.Things)
                    things.Clear();
                g.Count = 0;
            }
            _used.Clear();
            var items = CollectionsMarshal.AsSpan(world.Items);
            if (_shown.Length < _names.Count)
                _shown = new bool[_names.Count + 8];
            for (int i = 0; i < _names.Count; i++)
                _shown[i] = world.LayerVisible(_names[i]);
            for (int i = 0; i < items.Length && i < _count; i++)
            {
                var item = items[i];
                ref var k = ref _known[i];
                if (!item.Visible || !_shown[k.Layer])
                    continue;
                int simple = level(item);
                if (simple < 0)
                    continue;
                var g = k.Group;
                if (simple > 0 && g.Simple == null)
                {
                    simple = 0;
                    if (!g.Whole && !g.Asks && !Plain)
                    {
                        g.Asks = true;
                        Wanting.Add(g);
                    }
                }
                if (g.Count++ == 0)
                    _used.Add(g);
                g.Things[simple].Add(item);
            }
            return _used;
        }

        /// <summary>Looks through the list of the world for what is new in it.</summary>
        public void Learn(RenderWorld world)
        {
            var items = CollectionsMarshal.AsSpan(world.Items);
            if (_known.Length < items.Length)
                Array.Resize(ref _known, Math.Max(items.Length, _known.Length * 2));
            int other = Math.Abs(items.Length - _count);
            for (int i = 0; i < items.Length && other <= items.Length / 4 + 16; i++)
                if (!ReferenceEquals(_known[i].Item, items[i]))
                    other++;
            // (another level: what the last one was drawn with is not kept)
            if (other > items.Length / 4 + 16)
                Reset();
            bool changed = other > 0;
            for (int i = 0; i < items.Length; i++)
            {
                var item = items[i];
                ref var k = ref _known[i];
                if (ReferenceEquals(k.Item, item) && ReferenceEquals(k.Own, item.MaterialOverride))
                    continue;
                changed = true;
                var key = (item.Model, item.Part, item.FloorOverride, item.MaterialOverride);
                if (!_groups.TryGetValue(key, out var group))
                {
                    _groups[key] = group = new Group(item.Model, item.Part, item.FloorOverride, item.MaterialOverride);
                    Waiting.Add(group);
                }
                if (!_layers.TryGetValue(item.Layer, out int layer))
                {
                    _layers[item.Layer] = layer = _names.Count;
                    _names.Add(item.Layer);
                }
                k = new Known { Item = item, Own = item.MaterialOverride, Group = group, Layer = layer };
            }
            if (items.Length < _count)
                Array.Clear(_known, items.Length, Math.Min(_count, _known.Length) - items.Length);
            _count = items.Length;
            if (!changed)
                return;
            Painted.Clear();
            for (int i = 0; i < _count; i++)
                if (_known[i].Group.Painted)
                    Painted.Add(_known[i].Item!);
        }

        /// <summary>These models are gone for good.</summary>
        public void Forget(IReadOnlyCollection<CpuModel> models)
        {
            var gone = models.ToHashSet();
            foreach (var key in _groups.Keys.Where(k => gone.Contains(k.Item1)).ToList())
                _groups.Remove(key);
            Waiting.RemoveAll(g => gone.Contains(g.Model));
            Wanting.RemoveAll(g => gone.Contains(g.Model));
        }

        /// <summary>All is looked up anew.</summary>
        public void Reset()
        {
            _groups.Clear();
            _used.Clear();
            Waiting = [];
            Wanting = [];
            Painted.Clear();
            Array.Clear(_known);
            _count = 0;
        }
    }

    private readonly Gathering _scene = new() { Plain = Plainer >= 2 };

    // ---------------------------------------------------------------- where the models lie

    /// <summary>
    /// The driver draws from any place of a large buffer: the models lie together, and between two draws nothing is set. ANGLE, which the editor's views go through, can (EXT_base_instance), and so can OpenGL 4.2.
    /// Without that every model has buffers of its own, as it was up to 0.9.75.
    /// </summary>
    private readonly bool _together;
    /// <summary>And it takes many draws in one call (OpenGL 4.3).</summary>
    private readonly bool _atOnce;
    /// <summary>glDrawElementsInstancedBaseVertexBaseInstance: mode, count, type, indices, things, corner, first thing.</summary>
    private readonly unsafe delegate* unmanaged<uint, uint, uint, void*, uint, int, uint, void> _drawFrom;

    /// <summary>For a check, of the renderers made from now on: 1 — a call for each surface though the card can take many at once; 2 — the old way, a buffer for each model and no simpler copies.</summary>
    public static int Plainer { get; set; }

    private static unsafe (bool Together, bool AtOnce, nint DrawFrom) Abilities(GlDevice device)
    {
        nint Find(string name) => device.Gl.Context.TryGetProcAddress(name, out nint at) ? at : 0;
        bool Since(int major, int minor) => !device.IsEs && device.Version.Split('.', ' ') is [var a, var b, ..] && int.TryParse(a, out int x) && int.TryParse(b, out int y) && (x > major || x == major && y >= minor);
        nint draw = Since(4, 2) ? Find("glDrawElementsInstancedBaseVertexBaseInstance")
            : device.IsEs && device.Has("GL_EXT_base_instance") ? Find("glDrawElementsInstancedBaseVertexBaseInstanceEXT") : 0;
        bool together = draw != 0 && Plainer < 2;
        return (together, together && Plainer < 1 && Since(4, 3) && Find("glMultiDrawElementsIndirect") != 0, draw);
    }

    /// <summary>Places in a large buffer: what is given back is used again.</summary>
    internal sealed class Arena(int room)
    {
        private readonly SortedList<int, int> _free = [];
        public int Room { get; set; } = room;
        public int End { get; private set; }

        /// <summary>Where so many lie together; null — there is no such place.</summary>
        public int? Take(int count)
        {
            for (int i = 0; i < _free.Count; i++)
            {
                var (at, length) = (_free.Keys[i], _free.Values[i]);
                if (length < count)
                    continue;
                _free.RemoveAt(i);
                if (length > count)
                    _free.Add(at + count, length - count);
                return at;
            }
            if (End + count > Room)
                return null;
            End += count;
            return End - count;
        }

        public void Give(int at, int count)
        {
            _free.Add(at, count);
            int i = _free.IndexOfKey(at);
            if (i + 1 < _free.Count && at + count == _free.Keys[i + 1])
            {
                count += _free.Values[i + 1];
                _free.RemoveAt(i + 1);
                _free[at] = count;
            }
            if (i > 0 && _free.Keys[i - 1] + _free.Values[i - 1] == at)
            {
                (at, count) = (_free.Keys[i - 1], count + _free.Values[i - 1]);
                _free.RemoveAt(i);
                _free[at] = count;
            }
            if (at + count == End)
            {
                _free.Remove(at);
                End = at;
            }
        }
    }

    /// <summary>Models side by side in one set of buffers. The tiles of the ground have one of their own kind: there is more to say of their corners.</summary>
    private sealed class Shelf(bool ground, int corners, int indices)
    {
        public readonly bool Ground = ground;
        public readonly Arena Corners = new(corners), Indices = new(indices);
        public uint Vao, Vbo, Ibo, Shares;
    }

    /// <summary>Where a model lies: its corners and its indices; those of its simpler copies come later, for the whole of it or for a part.</summary>
    private sealed record GpuModel(Shelf Shelf, int Corner, int Corners, int Index, int Indices)
    {
        public Dictionary<int, (int At, int Count)>? Simple { get; set; }
    }

    private readonly List<Shelf> _shelves = [];
    private const int CornerBytes = CpuModel.Stride * sizeof(float), SharesBytes = 20, SmallShelf = 64 * 1024;
    private const uint SharesAttribute = 8, KindsAttribute = 9;

    private Shelf NewShelf(bool ground, int corners, int indices)
    {
        // (a small scene does with a small one; each next of a large level is twice as large as the last)
        int before = _shelves.Where(s => s.Ground == ground).Select(s => s.Corners.Room).DefaultIfEmpty(SmallShelf / 2).Max();
        int room = Math.Max(corners, Math.Min(before * 2, 2 * 1024 * 1024));
        return NewShelf(new Shelf(ground, room, Math.Max(indices, room * 4)), CornerBytes);
    }

    private unsafe Shelf NewShelf(Shelf shelf, uint corner)
    {
        var gl = _gl;
        uint Buffer(BufferTargetARB target, int count, int one)
        {
            uint id = gl.GenBuffer();
            gl.BindBuffer(target, id);
            gl.BufferData(target, (nuint)count * (nuint)one, null, BufferUsageARB.StaticDraw);
            return id;
        }
        shelf.Vao = gl.GenVertexArray();
        gl.BindVertexArray(shelf.Vao);
        shelf.Vbo = Buffer(BufferTargetARB.ArrayBuffer, shelf.Corners.Room, (int)corner);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, corner, (void*)0);
        gl.EnableVertexAttribArray(1);
        gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, corner, (void*)(3 * sizeof(float)));
        gl.EnableVertexAttribArray(2);
        gl.VertexAttribPointer(2, 2, VertexAttribPointerType.Float, false, corner, (void*)(6 * sizeof(float)));
        if (shelf.Ground)
        {
            shelf.Shares = Buffer(BufferTargetARB.ArrayBuffer, shelf.Corners.Room, SharesBytes);
            gl.EnableVertexAttribArray(SharesAttribute);
            gl.VertexAttribPointer(SharesAttribute, 4, VertexAttribPointerType.Float, false, SharesBytes, (void*)0);
            gl.EnableVertexAttribArray(KindsAttribute);
            gl.VertexAttribIPointer(KindsAttribute, 1, VertexAttribIType.UnsignedInt, SharesBytes, (void*)16);
        }
        shelf.Ibo = Buffer(BufferTargetARB.ElementArrayBuffer, shelf.Indices.Room, sizeof(uint));
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, _instanceVbo);
        for (uint i = 0; i < 5; i++)
        {
            gl.EnableVertexAttribArray(3 + i);
            gl.VertexAttribPointer(3 + i, 4, VertexAttribPointerType.Float, false, InstanceFloats * sizeof(float), (void*)(i * 4 * sizeof(float)));
            gl.VertexAttribDivisor(3 + i, 1);
        }
        gl.BindVertexArray(0);
        return shelf;
    }

    private static bool OnGroundShelf(CpuModel model) => model.Ground != null && model.Shares != null && model.Kinds != null;

    private unsafe GpuModel PutOnShelf(CpuModel model)
    {
        var gl = _gl;
        bool ground = OnGroundShelf(model);
        int corners = Math.Max(1, model.Vertices.Length / CpuModel.Stride), indices = Math.Max(1, model.Indices.Length);
        Shelf? shelf = null;
        int at = 0, from = 0;
        // without shelves a model has one for itself
        for (int i = 0; _together && i < _shelves.Count; i++)
        {
            var s = _shelves[i];
            if (s.Ground != ground || s.Corners.Take(corners) is not { } a)
                continue;
            if (s.Indices.Take(indices) is not { } b)
            {
                s.Corners.Give(a, corners);
                continue;
            }
            (shelf, at, from) = (s, a, b);
            break;
        }
        if (shelf == null)
        {
            shelf = _together ? NewShelf(ground, corners, indices) : NewShelf(new Shelf(ground, corners, indices), CornerBytes);
            if (_together)
                _shelves.Add(shelf);
            (at, from) = (shelf.Corners.Take(corners)!.Value, shelf.Indices.Take(indices)!.Value);
        }
        // (the buffer of the indices is a part of what is bound as an array object: here it goes by another name)
        gl.BindVertexArray(0);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, shelf.Vbo);
        fixed (float* p = model.Vertices)
            gl.BufferSubData(BufferTargetARB.ArrayBuffer, (nint)at * CornerBytes, (nuint)model.Vertices.Length * sizeof(float), p);
        if (ground)
        {
            var shares = SharesOf(model);
            gl.BindBuffer(BufferTargetARB.ArrayBuffer, shelf.Shares);
            fixed (float* p = shares)
                gl.BufferSubData(BufferTargetARB.ArrayBuffer, (nint)at * SharesBytes, (nuint)shares.Length * sizeof(float), p);
        }
        gl.BindBuffer(BufferTargetARB.CopyWriteBuffer, shelf.Ibo);
        fixed (uint* p = model.Indices)
            gl.BufferSubData(BufferTargetARB.CopyWriteBuffer, (nint)from * sizeof(uint), (nuint)model.Indices.Length * sizeof(uint), p);
        return new GpuModel(shelf, at, corners, from, indices);
    }

    /// <summary>Simpler copies that have become ready go to the card, for so long.</summary>
    private void UploadSimple(double budgetMs)
    {
        var wanting = _scene.Wanting;
        if (wanting.Count == 0)
            return;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        wanting.RemoveAll(g =>
        {
            if (g.Gpu == null || sw.Elapsed.TotalMilliseconds > budgetMs)
                return false;
            var simple = Coarse.Of(g.Model, g.Part, out bool never);
            if (never)
                g.Whole = true;
            if (simple == null)
                return never;
            g.Gpu.Simple ??= [];
            if (!g.Gpu.Simple.TryGetValue(g.Part, out var place))
                g.Gpu.Simple[g.Part] = place = PutSimple(g.Gpu.Shelf, simple);
            (g.Simple, g.SimpleAt) = (simple, place.At);
            return true;
        });
    }

    private unsafe (int At, int Count) PutSimple(Shelf shelf, Coarse simple)
    {
        var gl = _gl;
        int count = simple.Indices.Length;
        int? at = shelf.Indices.Take(count);
        if (at == null)
        {
            // the buffer of the indices grows
            int was = shelf.Indices.Room, room = Math.Max(was + count, was + was / 2);
            uint larger = gl.GenBuffer();
            gl.BindVertexArray(0);
            gl.BindBuffer(BufferTargetARB.CopyWriteBuffer, larger);
            gl.BufferData(BufferTargetARB.CopyWriteBuffer, (nuint)room * sizeof(uint), null, BufferUsageARB.StaticDraw);
            gl.BindBuffer(BufferTargetARB.CopyReadBuffer, shelf.Ibo);
            gl.CopyBufferSubData(CopyBufferSubDataTarget.CopyReadBuffer, CopyBufferSubDataTarget.CopyWriteBuffer, 0, 0, (nuint)was * sizeof(uint));
            gl.BindVertexArray(shelf.Vao);
            gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, larger);
            gl.BindVertexArray(0);
            gl.DeleteBuffer(shelf.Ibo);
            (shelf.Ibo, shelf.Indices.Room) = (larger, room);
            at = shelf.Indices.Take(count)!;
        }
        gl.BindVertexArray(0);
        gl.BindBuffer(BufferTargetARB.CopyWriteBuffer, shelf.Ibo);
        fixed (uint* p = simple.Indices)
            gl.BufferSubData(BufferTargetARB.CopyWriteBuffer, (nint)at.Value * sizeof(uint), (nuint)count * sizeof(uint), p);
        return (at.Value, count);
    }

    private void Free(GpuModel gpu)
    {
        gpu.Shelf.Corners.Give(gpu.Corner, gpu.Corners);
        gpu.Shelf.Indices.Give(gpu.Index, gpu.Indices);
        foreach (var (at, count) in gpu.Simple?.Values.ToArray() ?? [])
            gpu.Shelf.Indices.Give(at, count);
        // (an empty one goes, but for a small last one: the next picture of the panels wants it again)
        if (gpu.Shelf.Corners.End == 0 && (!_together || gpu.Shelf.Corners.Room > SmallShelf || _shelves.Count(s => s.Ground == gpu.Shelf.Ground) > 1))
            Drop(gpu.Shelf);
    }

    private void Drop(Shelf shelf)
    {
        _shelves.Remove(shelf);
        _gl.DeleteVertexArray(shelf.Vao);
        foreach (uint b in new[] { shelf.Vbo, shelf.Ibo, shelf.Shares })
            if (b != 0)
                _gl.DeleteBuffer(b);
    }

    // ---------------------------------------------------------------- where the things stand

    /// <summary>The places of all things of a pass go to the card: one for each, or one for each and every part, where the parts have places of their own.</summary>
    private void Place(List<Gathering.Group> groups)
    {
        int count = 0;
        foreach (var g in groups)
        {
            g.First = count;
            count += g.Count * (g.Places?.Length ?? 1);
        }
        if (_instances.Length < count * InstanceFloats)
            _instances = new float[Math.Max(count * InstanceFloats, _instances.Length * 2)];
        int o = 0;
        foreach (var g in groups)
            for (int p = 0; p < (g.Places?.Length ?? 1); p++)
                foreach (var things in g.Things)
                    if (things.Count > 0)
                        o = Fill(things, g.Places?[p], o);
        if (_together)
            UploadInstances(0, count);
    }

    private int Fill(List<RenderItem> items, Matrix4x4? inside, int o)
    {
        foreach (var item in CollectionsMarshal.AsSpan(items))
        {
            var m = inside is { } part ? part * item.World : item.World;
            MemoryMarshal.CreateSpan(ref m.M11, 16).CopyTo(_instances.AsSpan(o, 16));
            var t = item.Tint;
            _instances[o + 16] = t.X;
            _instances[o + 17] = t.Y;
            _instances[o + 18] = t.Z;
            _instances[o + 19] = item.Glow;
            o += InstanceFloats;
        }
        return o;
    }

    private unsafe void UploadInstances(int from, int count)
    {
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _instanceVbo);
        // (of a buffer that is said to change ANGLE copies the part a draw needs, at every draw; one that is said to stay it takes as it is)
        fixed (float* p = _instances)
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(count * InstanceFloats * sizeof(float)), p + from * InstanceFloats, _together ? BufferUsageARB.StaticDraw : BufferUsageARB.StreamDraw);
    }

    // ---------------------------------------------------------------- what is drawn

    /// <summary>One draw: a surface of all things of a group that take the same copy of it.</summary>
    private readonly record struct Piece(CpuMaterial Material, Shelf Shelf, Command Command, bool Large);

    /// <summary>What the card reads of a draw (DrawElementsIndirectCommand).</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Command
    {
        public uint Count, Things, Index;
        public int Corner;
        public uint First;
    }

    private Piece[] _pieces = new Piece[1024];
    /// <summary>Pieces with one key go with one call.</summary>
    private long[] _keys = new long[1024];
    private Command[] _commands = new Command[1024];
    private int _pieceCount;
    /// <summary>For the checks: what has been drawn in the last frame, thousands of triangles.</summary>
    private long _triangles;
    private uint _commandBuffer;
    /// <summary>The material the card has now; null — something else has been bound since.</summary>
    private CpuMaterial? _bound;
    private bool _boundWorld;

    /// <summary>All of a material that is told to the card (<see cref="BindMaterial"/>): every model has materials of its own, and most of them are the same ones.</summary>
    private readonly record struct Look(CpuTexture? Albedo, CpuTexture? Normal, CpuTexture? Specular, CpuTexture? Height, CpuTexture? Emissive, int Flags, (int, int)? Blend, Vector4 Colour, Vector4 Shine,
        Vector4 Relief, Vector4 Skin, Vector3 Glow);

    private readonly Dictionary<CpuMaterial, int> _looks = [];
    private readonly Dictionary<Look, int> _looksKnown = [];
    private readonly Dictionary<CpuTexture, int> _order = [];

    /// <summary>A small number for how a material looks: one for all that look the same.</summary>
    private int LookOf(CpuMaterial m)
    {
        if (_looks.TryGetValue(m, out int number))
            return number;
        int flags = (m.AlphaTest ? 1 : 0) | (m.OpacityOnly ? 2 : 0) | (m.WorldUv ? 4 : 0) | (m.Dyed ? 8 : 0) | (m.GlossMap ? 16 : 0) | (m.ReliefShadow ? 32 : 0) | (m.Unlit ? 64 : 0) | (m.Plant ? 128 : 0) | (m.Hair ? 256 : 0);
        var look = new Look(m.Albedo, m.Normal, m.Specular, m.Height, m.Emissive, flags, m.Blend, m.LinearColor, new Vector4(m.F0, m.Gloss), new Vector4(m.HeightScale, m.ReliefStep, m.ReliefLift, m.Thickness),
            new Vector4(m.Subsurface, m.SubsurfaceLevel), m.EmissiveColor);
        if (!_looksKnown.TryGetValue(look, out number))
            _looksKnown[look] = number = _looksKnown.Count + 1;
        return _looks[m] = number;
    }

    private int NumberOf(CpuTexture picture)
    {
        if (!_order.TryGetValue(picture, out int number))
            _order[picture] = number = _order.Count + 1;
        return number;
    }

    /// <summary>(Between two frames only: within one a number is of one look.)</summary>
    private void ForgetNumbers()
    {
        _looks.Clear();
        _looksKnown.Clear();
        _order.Clear();
    }

    private void Begin() => _pieceCount = 0;

    /// <summary>
    /// A surface of a group (by its number there), drawn with a material. <paramref name="setting"/> — what has to be set for it, a number of 39 bits: pieces with the same one, from the same shelf, go together;
    /// <paramref name="skip"/> — so many corners of the surface are left out from its beginning.
    /// </summary>
    private void Add(Gathering.Group g, int surface, CpuMaterial material, long setting, int skip = 0)
    {
        var (part, s) = g.Surfaces[surface];
        var gpu = g.Gpu!;
        int first = g.First + (g.Places == null ? 0 : part * g.Count);
        for (int level = 0; level < g.Things.Length; level++)
        {
            int things = g.Things[level].Count;
            if (things == 0)
                continue;
            var (index, count) = level > 0 && g.Simple!.RangeOf(surface, level) is { } simple ? (g.SimpleAt + simple.First, simple.Count) : (gpu.Index + s.FirstIndex + skip, s.IndexCount - skip);
            if (count > 0)
            {
                if (_pieceCount == _pieces.Length)
                {
                    Array.Resize(ref _pieces, _pieces.Length * 2);
                    Array.Resize(ref _keys, _keys.Length * 2);
                    Array.Resize(ref _commands, _commands.Length * 2);
                }
                _keys[_pieceCount] = setting << 24 | gpu.Shelf.Vao;
                _pieces[_pieceCount++] = new Piece(material, gpu.Shelf, new Command { Count = (uint)count, Things = (uint)things, Index = (uint)index, Corner = gpu.Corner, First = (uint)first }, level < 2 && !s.Material.AlphaTest);
                _triangles += (long)count * things / 3;
            }
            first += things;
        }
    }

    /// <summary>The pieces of a pass go to the card, those with the same setting side by side, or in the order they came in.</summary>
    private unsafe void Send(bool sort)
    {
        if (sort)
            Array.Sort(_keys, _pieces, 0, _pieceCount);
        if (!_atOnce || _pieceCount == 0)
            return;
        for (int i = 0; i < _pieceCount; i++)
            _commands[i] = _pieces[i].Command;
        if (_commandBuffer == 0)
            _commandBuffer = _gl.GenBuffer();
        _gl.BindBuffer(BufferTargetARB.DrawIndirectBuffer, _commandBuffer);
        fixed (Command* c = _commands)
            _gl.BufferData(BufferTargetARB.DrawIndirectBuffer, (nuint)(_pieceCount * sizeof(Command)), c, BufferUsageARB.StreamDraw);
    }

    /// <summary>Where the pieces end that want the same setting as this one.</summary>
    private int RunFrom(int i)
    {
        int to = i + 1;
        while (to < _pieceCount && _keys[to] == _keys[i])
            to++;
        return to;
    }

    /// <summary>Draws the pieces of a run; what they need is set.</summary>
    private unsafe int Draw(int from, int to)
    {
        var gl = _gl;
        gl.BindVertexArray(_pieces[from].Shelf.Vao);
        if (_atOnce)
        {
            gl.MultiDrawElementsIndirect(PrimitiveType.Triangles, DrawElementsType.UnsignedInt, (void*)((nint)from * sizeof(Command)), (uint)(to - from), (uint)sizeof(Command));
            return 1;
        }
        for (int i = from; i < to; i++)
        {
            var c = _pieces[i].Command;
            if (_together)
            {
                _drawFrom((uint)PrimitiveType.Triangles, c.Count, (uint)DrawElementsType.UnsignedInt, (void*)((nint)c.Index * sizeof(uint)), c.Things, c.Corner, c.First);
                continue;
            }
            gl.BindVertexArray(_pieces[i].Shelf.Vao);
            UploadInstances((int)c.First, (int)c.Things);
            gl.DrawElementsInstanced(PrimitiveType.Triangles, c.Count, DrawElementsType.UnsignedInt, (void*)((nint)c.Index * sizeof(uint)), c.Things);
        }
        return to - from;
    }

    /// <summary>
    /// The large solid things of the pass that is put together, their depth alone: what lies behind them is not lit in vain. A dot of the island was lit four times over on the whole, and light is the dearest of all here.
    /// </summary>
    private void LayDepth(Matrix4x4 viewProj)
    {
        var gl = _gl;
        _depth.Use();
        _depth.Set("uViewProj", viewProj);
        _depth.Set("uAlphaTest", 0);
        gl.ColorMask(false, false, false, false);
        // (a little farther than they are: the faces themselves pass afterwards, whatever the last bits say)
        gl.Enable(EnableCap.PolygonOffsetFill);
        gl.PolygonOffset(1f, 2f);
        for (int i = 0, to; i < _pieceCount; i = to)
        {
            to = i;
            while (to < _pieceCount && _pieces[to].Large && ReferenceEquals(_pieces[to].Shelf, _pieces[i].Shelf))
                to++;
            if (to > i)
                Draw(i, to);
            else
                to++;
        }
        gl.Disable(EnableCap.PolygonOffsetFill);
        gl.ColorMask(true, true, true, true);
        _lit.Use();
    }

    /// <summary>What throws a shadow, once put together, is drawn as often as the lamp has sides; the program of depth is in use.</summary>
    private void DrawShadows(bool oneSided)
    {
        int to;
        for (int i = 0; i < _pieceCount; i = to)
        {
            to = RunFrom(i);
            var m = _pieces[i].Material;
            // a wall has a face to the room only: from behind it lets the sun through, as in the game
            SetCulling(oneSided && !m.AlphaTest);
            bool holes = m.AlphaTest && m.Albedo != null;
            _depth.Set("uAlphaTest", holes ? 1 : 0);
            if (holes)
            {
                _gl.ActiveTexture(TextureUnit.Texture0);
                _gl.BindTexture(TextureTarget.Texture2D, TextureOf(m.Albedo!));
            }
            Draw(i, to);
        }
        _depth.Set("uAlphaTest", 0);
        SetCulling(false);
    }

    /// <summary>Puts together what throws a shadow; true — some of it is not on the card yet.</summary>
    private bool GatherShadows(List<Gathering.Group> groups, bool grass)
    {
        bool incomplete = false;
        Place(groups);
        Begin();
        foreach (var g in groups)
        {
            if (g.Gpu == null)
            {
                incomplete = true;
                continue;
            }
            for (int s = 0; s < g.Surfaces.Length; s++)
            {
                var m = g.Surfaces[s].Surface.Material;
                // stains and glass cast no shadow [assumption], grass does (FUN_1001b4950)
                if (!m.Hidden && (!m.Transparent || m.Plant && grass))
                    Add(g, s, m, !m.AlphaTest ? 0 : m.Albedo != null ? 1 + NumberOf(m.Albedo) : 1);
            }
        }
        Send(sort: true);
        return incomplete;
    }

    // ---------------------------------------------------------------- what is worth it

    /// <summary>How a camera sees what is small and far.</summary>
    private readonly struct Sight(Camera camera, int height, float hazeEnds)
    {
        private readonly Vector3 _eye = camera.Eye;
        private readonly bool _parallel = camera.Orthographic;
        /// <summary>Dots to a centimetre: at one centimetre from the eye, of a parallel view everywhere.</summary>
        private readonly float _dots = height / (2 * MathF.Tan(camera.FovDegrees * MathF.PI / 360) * (camera.Orthographic ? camera.Distance : 1));

        /// <summary>How simple a copy of a thing is good enough (<see cref="Coarse"/>); −1 — it is less than a dot, or the haze hides it whole.</summary>
        public int LevelOf(RenderItem item)
        {
            if (item.Tint.W > 0)
                return 0;
            var ball = item.Ball;
            if (item.Model.Plants)
                return Grass(ball) > 0 ? 0 : -1;
            float away = _parallel ? 1 : Vector3.Distance(new Vector3(ball.X, ball.Y, ball.Z), _eye) - ball.W;
            if (away <= 0)
                return 0;
            float dots = ball.W * _dots / away;
            return dots > 1.1f && (_parallel || away < hazeEnds || item.Model.Ground != null || item.Model.IsWater) ? Coarse.LevelFor(dots) : -1;
        }

        /// <summary>How much of the grass of a cell is drawn, the tall tufts first: all of it where one works, none where a tuft is two dots high.</summary>
        public float Grass(Vector4 ball)
        {
            float away = (_parallel ? 900 / _dots : Vector3.Distance(new Vector3(ball.X, ball.Y, ball.Z), _eye) * 900 / _dots) - 2500, left = Math.Clamp(1 - away / 5500, 0, 1);
            return left * left;
        }
    }
}
