using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;

namespace Eck.Core.Levels;

/// <summary>What one step of editing did to a record of the level (the view follows these).</summary>
public enum LevelChangeKind
{
    Moved,
    Added,
    Removed,
    /// <summary>Its template is another one or changed: what it looks like may be different (the place is the same).</summary>
    Template,
    /// <summary>Its moving parts stand otherwise: a door's leaf (0.9.50).</summary>
    Parts,
}

/// <summary>
/// A record of the level that changed: an <see cref="RfcPlacement"/>, an <see cref="RfcObjectInstance"/>, an
/// <see cref="RfcCreature"/>, a light (<see cref="RfcNode"/> of chunk 0x3D000000) or the level grid
/// <see cref="RfcGridChunk"/> (walls and floors, <see cref="LevelChangeKind.Moved"/>).
/// </summary>
public readonly record struct LevelChange(object Record, LevelChangeKind Kind);

/// <summary>
/// A level being edited: the parsed file of a game level (or its edited copy from a project) and the changes made to
/// it, with undo and redo. Editable records are the furniture placements (chunk 0x3DE10000, Objlib.rpk models) and
/// the objects of the level's database (chunk 0xDBC0: doors, chests, items, mechanisms, triggers) and the creatures
/// (chunk 0xCAC00001: place and turn, copies, removal, new ones of the level's creature base) and the level grid
/// (chunk 0x3DED: cells, walls and doorways painted with <see cref="GridBrush"/>) and the lights (light nodes of chunk
/// 0x3D000000: place, colour, intensity, range, copies, removal, new ones) and the ground, a file of its own (<see cref="Ground"/>). Every chunk
/// the edits do not touch is written back byte for byte (<see cref="RfcWriter"/>).
/// <para>
/// A light added or removed shifts the numbers of the nodes after it: the node numbers in other nodes (1-based: the
/// parent, and the reference of a node that shares another's data — instanced meshes) are shifted with them; a node
/// another one points at is not removed. A level whose last light is removed loses its nodes chunk (two levels of the game have none); undo puts
/// it back where it was.
/// </para>
/// <para>
/// Links between database objects point at templates, not at instances (docs/ENTITY_SYSTEM.md §5), so removing or
/// adding an instance does not shift any reference. An instance's sub-chunks of node poses (0x3DE0ECAC, level space)
/// move with it.
/// </para>
/// </summary>
public sealed class LevelDocument
{
    private readonly List<LevelEdit> _done = new(), _undone = new();
    /// <summary>The edits of a <see cref="Batch"/> being made (null — none): they go into the history as one.</summary>
    private List<LevelEdit>? _batch;
    private int _savedDepth;
    private bool _savedLost;
    private CreatureChunk? _creatures;
    private RfcRawTopChunk? _creatureRaw;
    /// <summary>The largest template id of the creature base when the level was opened: larger ones the kit made.</summary>
    private uint _baseMaxAtOpen;
    /// <summary>The level's nodes chunk, also while it is out of the file (its last node removed, or made for a new light).</summary>
    private RfcNodesChunk? _nodesChunk;

    public LevelDocument(AssetPath source, byte[] data)
    {
        Source = source;
        File = RfcReader.Parse(data);
        if (!LevelScene.IsLevel(File))
            throw new InvalidDataException($"{source}: это не уровень (нет блоков сетки и расстановки)");
        if (File.Chunks.Any(c => c is RfcRawTopChunk raw && raw.Type == RfcChunkTypes.Placements))
            throw new InvalidDataException($"{source}: блок расстановки объектов имеет неизвестное устройство — уровень не редактируется");
        _creatureRaw = File.Chunks.OfType<RfcRawTopChunk>().FirstOrDefault(c => c.Type == LevelCreatures.Chunk);
        if (_creatureRaw != null)
        {
            // creatures are edited only when the split writes the chunk back exactly
            var split = CreatureChunk.Parse(_creatureRaw.Chunk.Data);
            if (split != null && split.Write().AsSpan().SequenceEqual(_creatureRaw.Chunk.Data))
            {
                _creatures = split;
                // copies made before 0.9.57 shared a record: the game stops for ever when one of them is wounded in sight of another
                Separated = CreatureRecords.Separate(split);
                if (Separated > 0)
                {
                    SyncCreatures();
                    MarkUnsaved();
                    Log.Info("level", $"{source}: существ с общей записью — {Separated}, каждому дана своя");
                }
                _baseMaxAtOpen = CreatureBase?.MaxId ?? 0;
            }
            else
                Log.Warn("level", $"{source}: блок существ не разобран до байта — существа не правятся");
        }
    }

    /// <summary>The level's creatures (records 0xCAC0CA00), empty when it has none or they cannot be edited.</summary>
    public IReadOnlyList<RfcCreature> Creatures => (IReadOnlyList<RfcCreature>?)_creatures?.Creatures ?? [];
    /// <summary>How many creatures got a record of their own when the level was opened (<see cref="CreatureRecords"/>); it is to be saved then.</summary>
    public int Separated { get; }
    /// <summary>The level has a creature chunk the document can edit.</summary>
    public bool CreaturesEditable => _creatures != null;

    /// <summary>
    /// The level's creature base as it is now (a copy to read; null when the creatures are not edited or the chunks
    /// before the first creature are not one base that holds together).
    /// </summary>
    public CreatureBase? CreatureBase => _creatures != null ? CreatureBase.Parse(_creatures.Head) : null;

    /// <summary>The character record of a creature's template (null for one of another base or a missing template); of the player's character — his own.</summary>
    public byte[]? CharacterOf(RfcCreature c) => IsHero(c) ? Hero!.Record : c.FromLevelBase ? CreatureBase?.Record(c.Template) : null;

    /// <summary>The player's character (0.9.61); null — nobody looks after him here.</summary>
    public LevelHero? Hero { get; private set; }

    /// <summary>The project's character is this one now (the level was opened, another project came): no edit of the level.</summary>
    public void TakeHero(byte[] record)
    {
        if (Hero == null)
            Hero = new LevelHero(record);
        else if (!Hero.Record.AsSpan().SequenceEqual(record))
        {
            Hero.Put(record);
            Publish([new LevelChange(Hero, LevelChangeKind.Template)]);
        }
    }

    /// <summary>Whether this stands for the player's character, not for a creature of the level.</summary>
    public bool IsHero(RfcCreature c) => ReferenceEquals(c, Hero?.Creature);

    /// <summary>The level of the game this document is (and replaces in a test copy or a mod).</summary>
    public AssetPath Source { get; }
    public RfcFile File { get; }
    public IEnumerable<RfcPlacement> Placements => File.Placements;
    public RfcObjectDbChunk? ObjectDb => File.ObjectDb;
    public IReadOnlyList<RfcObjectInstance> Instances => (IReadOnlyList<RfcObjectInstance>?)File.ObjectDb?.Instances ?? [];

    /// <summary>Grows with every change, undo and redo.</summary>
    public int Version { get; private set; }
    /// <summary>
    /// Changed since it was opened or last saved. The character's place alone does not count: it is no part of the level's file,
    /// the project keeps it at once (<see cref="LevelStarts"/>).
    /// </summary>
    public bool Dirty => _savedLost || (_done.Count > _savedDepth ? _done.Skip(_savedDepth) : _undone.Skip(Math.Max(0, _undone.Count - (_savedDepth - _done.Count)))).Any(e => e.Counts);
    public bool CanUndo => _done.Count > 0;
    public bool CanRedo => _undone.Count > 0;
    public string? UndoText => _done.Count > 0 ? _done[^1].Text : null;
    public string? RedoText => _undone.Count > 0 ? _undone[^1].Text : null;
    public int Edits => _done.Count;

    /// <summary>Raised after every change (a new edit, undo, redo) with what changed.</summary>
    public event Action<IReadOnlyList<LevelChange>>? Changed;

    /// <summary>The level file as it is now.</summary>
    public byte[] Write() => RfcWriter.Write(File);

    /// <summary>The current state is not saved anywhere the user keeps (a recovered autosave).</summary>
    public void MarkUnsaved() => _savedLost = true;

    /// <summary>The current state is what is on disk now.</summary>
    public void MarkSaved()
    {
        _savedDepth = _done.Count;
        _savedLost = false;
    }

    // ---------------------------------------------------------------- reading

    /// <summary>
    /// Where the player's character stands when the game begins here (0.9.50): moved and turned as the level's records are, with
    /// the same undo, though the file has nothing of it. Null — the level has no such place (nobody arrives in it).
    /// </summary>
    public LevelStart? Start { get; set; }

    /// <summary>The matrix of a placement or an instance (row vectors, level space).</summary>
    public static Matrix4x4 MatrixOf(object record) => record switch
    {
        LevelStart s => s.Matrix,
        RfcPlacement p => p.LocalMatrix,
        RfcObjectInstance i => i.LocalMatrix,
        RfcCreature c => c.Matrix,
        RfcNode n => n.LocalMatrix,
        _ => throw new ArgumentException($"Не запись уровня: {record}"),
    };

    /// <summary>Scale limits of <see cref="Scaled"/>: a tenth to ten times the model's own size.</summary>
    public const float MinScale = 0.1f, MaxScale = 10f;

    /// <summary>
    /// Records the game draws scaled: placements (a stool twice as big in the menu, 0.4.0) and object-database
    /// instances (a chest of drawers and a barrel lid twice as big, scale02). Creatures keep a place and a turn only;
    /// a light has its range instead.
    /// </summary>
    public static bool CanScale(object record) => record is RfcPlacement or RfcObjectInstance;

    /// <summary>The size of a matrix against the model's own: the mean length of its three axis rows (1 — as made).</summary>
    public static float ScaleOf(Matrix4x4 m) =>
        (new Vector3(m.M11, m.M12, m.M13).Length() + new Vector3(m.M21, m.M22, m.M23).Length() + new Vector3(m.M31, m.M32, m.M33).Length()) / 3f;

    /// <summary>The sizes along the model's own axes X, Y, Z (the lengths of the matrix rows; 1 — as made).</summary>
    public static Vector3 AxisScales(Matrix4x4 m) =>
        new(new Vector3(m.M11, m.M12, m.M13).Length(), new Vector3(m.M21, m.M22, m.M23).Length(), new Vector3(m.M31, m.M32, m.M33).Length());

    /// <summary>
    /// The matrix with its size along one of the model's own axes (0 — X, 1 — Y, 2 — Z) at <paramref name="scale"/>
    /// (kept within <see cref="MinScale"/>–<see cref="MaxScale"/>); the other axes, the turn and the point stay. Along
    /// the model's own axis, so the matrix stays without a skew.
    /// </summary>
    public static Matrix4x4 ScaledAlong(Matrix4x4 m, int axis, float scale)
    {
        var now = AxisScales(m);
        float current = axis == 0 ? now.X : axis == 1 ? now.Y : now.Z;
        if (!(current > 1e-6f) || !float.IsFinite(scale) || axis is < 0 or > 2)
            return m;
        float k = Math.Clamp(scale, MinScale, MaxScale) / current;
        var to = Matrix4x4.CreateScale(axis == 0 ? k : 1, axis == 1 ? k : 1, axis == 2 ? k : 1) * m;
        to.Translation = m.Translation;
        return to;
    }

    /// <summary>
    /// The matrix at another size (<paramref name="scale"/> × the model's own, kept within <see cref="MinScale"/>–
    /// <see cref="MaxScale"/>) about its own point: the turn and the tilt stay, the point stays exactly.
    /// </summary>
    public static Matrix4x4 Scaled(Matrix4x4 m, float scale)
    {
        float now = ScaleOf(m);
        if (!(now > 1e-6f) || !float.IsFinite(scale))
            return m;
        var to = Matrix4x4.CreateScale(Math.Clamp(scale, MinScale, MaxScale) / now) * m;
        to.Translation = m.Translation;
        return to;
    }

    public bool Contains(object record) => record switch
    {
        RfcPlacement p => PlacementList?.Contains(p) == true,
        RfcObjectInstance i => File.ObjectDb?.Instances.Contains(i) == true,
        RfcCreature c => _creatures?.Creatures.Contains(c) == true,
        RfcNode n => LevelLight.IsEditable(n) && NodeList?.Contains(n) == true,
        LevelStart s => ReferenceEquals(s, Start),
        _ => false,
    };

    /// <summary>Position of a record in its list (placements or instances), −1 when it is not in the level.</summary>
    public int IndexOf(object record) => record switch
    {
        RfcPlacement p => PlacementList?.IndexOf(p) ?? -1,
        RfcObjectInstance i => File.ObjectDb?.Instances.IndexOf(i) ?? -1,
        RfcCreature c => _creatures?.Creatures.IndexOf(c) ?? -1,
        RfcNode n => NodeList?.IndexOf(n) ?? -1,
        _ => -1,
    };

    private List<RfcPlacement>? PlacementList => File.Chunks.OfType<RfcPlacementsChunk>().FirstOrDefault()?.Items;
    private List<RfcNode>? NodeList => File.Chunks.OfType<RfcNodesChunk>().FirstOrDefault()?.Nodes;

    /// <summary>The level's lights the kit edits (light nodes at the root of chunk 0x3D000000), in the file's order.</summary>
    public IReadOnlyList<RfcNode> Lights => NodeList?.Where(LevelLight.IsEditable).ToList() ?? [];

    // ---------------------------------------------------------------- edits

    /// <summary>Puts a record at a new matrix (its node poses move with it).</summary>
    public void Move(object record, Matrix4x4 to, string? text = null)
    {
        Require(record);
        if (record is LevelStart start)
        {
            PlaceStart(start.PlaceOf(to), text);
            return;
        }
        if (record is RfcCreature c)
        {
            var moved = c.Copy();
            moved.SetMatrix(to);
            if (!moved.Body.AsSpan().SequenceEqual(c.Body))
                Do(new CreatureEdit(c, (byte[])c.Body.Clone(), moved.Body, text ?? $"Передвинуть «{Describe(record)}»"));
            return;
        }
        var before = RecordState.Of(record);
        var after = before.MovedTo(record, to);
        if (before.SameAs(after))
            return;
        Do(new MoveEdit(record, before, after, text ?? $"Передвинуть «{Describe(record)}»"));
    }

    /// <summary>The character begins at another place (one edit); nothing happens when it stands there already.</summary>
    public void PlaceStart(StandPlace to, string? text = null)
    {
        var start = Start ?? throw new InvalidOperationException("В этом уровне нет места персонажа");
        if (start.Now != to)
            Do(new StartEdit(start, start.Now, to, text ?? "Передвинуть «персонажа»"));
    }

    /// <summary>The level's own templates (chunk 0xDBDB) as they are now, null without them.</summary>
    public RdbDatabase? LevelTemplates => File.ObjectDb?.Templates is { } t ? RdbDatabase.Parse(t) : null;

    /// <summary>
    /// An object takes another template record: in place when it has a level template no other object uses, else
    /// a new level template after the last (kind <paramref name="indexKind"/> in the index) that only it uses — so
    /// other objects of the old template stay as they were.
    /// </summary>
    public void SetObjectTemplate(RfcObjectInstance inst, byte[] record, uint indexKind, string text)
    {
        Require(inst);
        var odb = File.ObjectDb!;
        var chunk = odb.SubChunks.FirstOrDefault(c => c.Type == RfcChunkTypes.ObjectTemplates)
                    ?? throw new InvalidOperationException("В уровне нет своих шаблонов (блок 0xDBDB)");
        var before = chunk.Data;
        bool own = inst.UsesLevelTemplate && odb.Instances.Count(i => i.Ref == inst.Ref) == 1;
        byte[] after;
        uint reference = inst.Ref;
        if (own)
        {
            if (RdbDatabase.Parse(before).Record(inst.TemplateId) is { } now && now.AsSpan().SequenceEqual(record))
                return;
            after = Levels.LevelTemplates.Replace(before, inst.TemplateId, record);
        }
        else
        {
            uint id = Levels.LevelTemplates.NextId(before);
            after = Levels.LevelTemplates.Add(before, id, indexKind, record);
            reference = RfcObjectInstance.LevelTemplateBit | id;
        }
        Do(new TemplateEdit(inst, before, after, inst.Ref, reference, text));
    }

    /// <summary>
    /// A thing a creature holds or wears takes another template record (0.9.47): in place when it is a level template that
    /// nothing else of the level names, else a new level template after the last. <paramref name="swap"/> puts the new
    /// reference into the creature's record (<see cref="CharacterRecord.WithHeld"/>, <see cref="CharacterRecord.WithWorn"/>).
    /// One edit (one Ctrl+Z); other creatures and things of the old template stay as they were.
    /// </summary>
    public void SetCreatureThing(RfcCreature c, uint reference, byte[] record, uint indexKind, Func<byte[], uint, byte[]> swap, string text)
    {
        Require(c);
        var odb = File.ObjectDb ?? throw new InvalidOperationException("В уровне нет базы объектов (блок 0xDBC0)");
        var chunk = odb.SubChunks.FirstOrDefault(x => x.Type == RfcChunkTypes.ObjectTemplates)
                    ?? throw new InvalidOperationException("В уровне нет своих шаблонов (блок 0xDBDB)");
        var before = chunk.Data;
        var table = RdbDatabase.Parse(before);
        uint own = reference & 0x3FFFFFFF;
        if ((reference & RfcObjectInstance.LevelTemplateBit) != 0 && table.Contains(own) && OnlyThing(reference, c, table))
        {
            if (!table.Record(own).AsSpan().SequenceEqual(record))
                Do(new ThingEdit(c, before, Levels.LevelTemplates.Replace(before, own, record), text));
            return;
        }
        uint id = Levels.LevelTemplates.NextId(before);
        var after = Levels.LevelTemplates.Add(before, id, indexKind, record);
        Batch(text, () =>
        {
            Do(new TableEdit(before, after, text));
            SetCharacter(c, swap(CharacterOf(c)!, RfcObjectInstance.LevelTemplateBit | id), text);
        });
    }

    /// <summary>Whether nothing but this creature names a level template: no object of the level, no chest, no other character.</summary>
    private bool OnlyThing(uint reference, RfcCreature c, RdbDatabase table)
    {
        if (File.ObjectDb!.Instances.Any(i => i.Ref == reference) || _creatures!.Creatures.Any(x => x != c && x.FromLevelBase && x.Template == c.Template))
            return false;
        if (CreatureBase is { } people)
            foreach (var e in people.Entries.Where(e => e.Id != c.Template))
                if (people.Record(e.Id) is { } r && CharacterRecord.IsValid(r) &&
                    (CharacterRecord.Hand(r, 0) == reference || CharacterRecord.Hand(r, 1) == reference || CharacterRecord.Worn(r).Contains(reference) ||
                     CharacterRecord.Inventory(r).Any(i => i.Ref == reference)))
                    return false;
        return !table.Entries.Any(e => table.Part(e.Id, RdbPart.Container) is { } box && ContainerPart.IsValid(box) && ContainerPart.Entries(box).Any(i => i.Ref == reference));
    }

    /// <summary>
    /// Several changes of the level's templates as one edit (one Ctrl+Z): objects take templates of their own, records
    /// get other bytes (<see cref="TemplateChange"/>); <paramref name="subject"/> — the object whose properties these are.
    /// Nothing happens when nothing changed.
    /// </summary>
    public void ChangeTemplates(RfcObjectInstance subject, string text, Action<TemplateChange> change)
    {
        Require(subject);
        var odb = File.ObjectDb ?? throw new InvalidOperationException("В уровне нет базы объектов");
        var chunk = odb.SubChunks.FirstOrDefault(c => c.Type == RfcChunkTypes.ObjectTemplates)
                    ?? throw new InvalidOperationException("В уровне нет своих шаблонов (блок 0xDBDB)");
        var c = new TemplateChange(chunk.Data, odb.Instances);
        change(c);
        var refs = c.Refs.Where(r => r.Key.Ref != r.Value).Select(r => (r.Key, r.Key.Ref, r.Value)).ToList();
        if (refs.Count == 0 && c.Table.AsSpan().SequenceEqual(chunk.Data))
            return;
        Do(new TemplatesEdit(subject, chunk.Data, c.Table, refs, text));
    }

    /// <summary>An object's variant (a door: bit 0 — it starts locked).</summary>
    public void SetVariant(RfcObjectInstance inst, uint variant, string text)
    {
        Require(inst);
        if (inst.Variant != variant)
            Do(new VariantEdit(inst, inst.Variant, variant, text));
    }

    /// <summary>
    /// An object's moving parts stand otherwise (its sub-chunks of poses, <see cref="NodePose"/>; a door's leaves —
    /// <see cref="DoorLeaf.Pose"/>), as one edit; nothing happens when nothing changed.
    /// </summary>
    public void SetPoses(RfcObjectInstance inst, IReadOnlyList<RfcRawChunk> chunks, string text)
    {
        Require(inst);
        if (inst.SubChunks.Count == chunks.Count && inst.SubChunks.Zip(chunks).All(p => p.First.Type == p.Second.Type && p.First.Data.AsSpan().SequenceEqual(p.Second.Data)))
            return;
        Do(new PosesEdit(inst, inst.SubChunks.ToList(), chunks.ToList(), text));
    }

    /// <summary>The creature takes another template of the level's creature base (who it is: its look, things, roles).</summary>
    public void SetTemplate(RfcCreature c, uint template, string? text = null)
    {
        Require(c);
        if (!c.FromLevelBase || CreatureBase?.Contains(template) != true)
            throw new InvalidOperationException($"В базе существ уровня нет шаблона {template}");
        var after = c.Copy();
        after.SetTemplate(template);
        if (!after.Body.AsSpan().SequenceEqual(c.Body))
            Do(new CreatureEdit(c, (byte[])c.Body.Clone(), after.Body, text ?? $"Сменить шаблон «{Describe(c)}»"));
    }

    /// <summary>
    /// The creature takes another character record (what it holds and wears): a template of its own in the level's
    /// creature base — a new one after the last, or, when the kit made its template in this document and no other
    /// creature uses it, that one with the new bytes. Other creatures of the old template stay as they were.
    /// </summary>
    public void SetCharacter(RfcCreature c, byte[] record, string? text = null)
    {
        if (IsHero(c))
        {
            if (Characters.Hero.Problem(record) is { } why)
                throw new ArgumentException(why);
            if (!Hero!.Record.AsSpan().SequenceEqual(record))
                Do(new HeroEdit(Hero, Hero.Record, record, text ?? "Персонаж игрока"));
            return;
        }
        Require(c);
        if (!c.FromLevelBase || CreatureBase is not { } b || !b.Contains(c.Template))
            throw new InvalidOperationException("У этого существа нет записи в базе существ уровня");
        if (!CharacterRecord.IsValid(record))
            throw new ArgumentException("Запись персонажа не сходится по размеру");
        if (b.Record(c.Template) is { } now && now.AsSpan().SequenceEqual(record))
            return;
        uint template = c.Template;
        bool own = template > _baseMaxAtOpen && _creatures!.Creatures.Count(x => x.FromLevelBase && x.Template == template) == 1;
        if (own)
            b.Replace(template, record);
        else
            template = b.Add(record, b.Entries.First(e => e.Id == c.Template).X);
        var after = c.Copy();
        after.SetTemplate(template);
        Do(new CreatureBaseEdit(c, _creatures!.Head, b.Write(), (byte[])c.Body.Clone(), after.Body, text ?? $"Снаряжение «{Describe(c)}»"));
    }

    /// <summary>
    /// The creature gets a template only it uses — a copy of its own after the last — so that an event can speak of it alone; nothing happens when
    /// it has one. Returns the template it has then.
    /// </summary>
    public uint OwnTemplate(RfcCreature c, string? text = null)
    {
        Require(c);
        if (!c.FromLevelBase || CreatureBase is not { } b || b.Record(c.Template) is not { } record)
            throw new InvalidOperationException("У этого существа нет записи в базе существ уровня");
        if (_creatures!.Creatures.Count(x => x.FromLevelBase && x.Template == c.Template) == 1)
            return c.Template;
        uint template = b.Add(record, b.Entries.First(e => e.Id == c.Template).X);
        var after = c.Copy();
        after.SetTemplate(template);
        Do(new CreatureBaseEdit(c, _creatures.Head, b.Write(), (byte[])c.Body.Clone(), after.Body, text ?? $"Свой номер «{Describe(c)}»"));
        return template;
    }

    /// <summary>The level grid (chunk 0x3DED: walls, floors), null when the level has none.</summary>
    public RfcGridChunk? Grid => File.Grid;

    /// <summary>The level grid takes new arrays (a stroke of the brush) as one edit; nothing happens when nothing changed.</summary>
    public void SetGrid(GridState after, string text)
    {
        var grid = Grid ?? throw new InvalidOperationException("В уровне нет сетки стен и пола (блок 0x3DED)");
        var before = GridState.Of(grid);
        if (before.SameAs(after))
            return;
        Do(new GridEdit(grid, before, after, text));
    }

    /// <summary>The ground of the level as it is edited (0.9.70): the project keeps it beside the level's file; null — the level has none, or it was not read.</summary>
    public Ground? Ground { get; private set; }
    /// <summary>The game's own file of the ground, which the project's changes are told from; null — the level has none in the game.</summary>
    public byte[]? GroundFile { get; private set; }

    /// <summary>The ground read when the level was opened, or a new flat one laid under a level without: no edit by itself.</summary>
    public void TakeGround(Ground? ground, byte[]? file) => (Ground, GroundFile) = (ground, file);

    /// <summary>What of the ground the project keeps (<see cref="Levels.Ground.Changes"/>); empty — nothing.</summary>
    public byte[] GroundChanges() => Ground?.Changes(GroundFile) ?? [];

    /// <summary>A stroke of the brush over the ground, already made there, as one edit.</summary>
    public void SetGround(GroundChange change, string text) => Do(new GroundEdit(Ground ?? throw new InvalidOperationException("У уровня нет земли"), change, text));

    /// <summary>Another set of grass, stones and earth for a ground of the project's own (that of a level of the game has its paint in it).</summary>
    public void SetGroundPalette(string palette, string text)
    {
        if (Ground is not { IsNew: true } ground)
            throw new InvalidOperationException("У земли уровня игры набор свой: в нём записана её раскраска");
        if (!ground.File.Palette.Equals(palette, StringComparison.OrdinalIgnoreCase))
            Do(new GroundPaletteEdit(ground, ground.File.Palette, palette, text));
    }

    /// <summary>The last edits become one step of the undo (a stroke that has also laid ground under a cell).</summary>
    public void Join(int count, string text)
    {
        if (_batch != null || count < 2 || _done.Count < count || _undone.Count > 0 || _savedDepth > _done.Count - count && _savedDepth <= _done.Count && _savedDepth != _done.Count)
            return;
        bool saved = _savedDepth == _done.Count;
        var edits = _done.GetRange(_done.Count - count, count);
        _done.RemoveRange(_done.Count - count, count);
        _done.Add(new BatchEdit(edits, text));
        if (saved)
            _savedDepth = _done.Count;
        Publish([]);
    }

    public void Remove(object record)
    {
        Require(record);
        if (record is LevelStart)
            throw new InvalidOperationException("Персонажа не удалить: с его места начинается игра. Передвинуть — G или мышью.");
        if (record is RfcNode n && NodeList!.Any(x => x.Parent == IndexOf(n) + 1 || x.Ref == IndexOf(n) + 1))
            throw new InvalidOperationException("На этот узел ссылаются другие узлы уровня (он им родитель или делит с ними данные) — его не удалить");
        Do(new ListEdit(record, IndexOf(record), add: false, $"Удалить «{Describe(record)}»"));
    }

    /// <summary>
    /// A new light at <paramref name="at"/>: a round light as the game's level lights are written
    /// (<see cref="LevelLight.NewNode"/>), at the end of the level's nodes; a level without nodes gets the chunk where
    /// the game's levels have it (after the grid and materials, before the furniture).
    /// </summary>
    public RfcNode AddLight(Vector3 at, Vector3? srgb = null, float intensity = LevelLight.DefaultIntensity, float range = LevelLight.DefaultRange)
    {
        var n = LevelLight.NewNode(at, srgb, intensity, range);
        Do(new ListEdit(n, NodeList?.Count ?? 0, add: true, "Добавить свет"));
        return n;
    }

    /// <summary>A light takes another colour (sRGB, 0…1), intensity and range (its node radius follows the range).</summary>
    public void SetLight(RfcNode light, Vector3 srgb, float intensity, float range, string? text = null)
    {
        Require(light);
        if (!float.IsFinite(intensity) || intensity < 0 || !float.IsFinite(range) || range <= 0 ||
            !float.IsFinite(srgb.X) || !float.IsFinite(srgb.Y) || !float.IsFinite(srgb.Z))
            throw new ArgumentException("Сила света — от 0, дальность — больше 0");
        var after = LevelLight.WithValues(light.TypeData, srgb, intensity, range);
        if (after.AsSpan().SequenceEqual(light.TypeData) && light.Radius == range)
            return;
        Do(new LightEdit(light, light.TypeData, light.Radius, after, range, text ?? $"Свет «{Describe(light)}»"));
    }

    /// <summary>
    /// A new furniture record of an Objlib.rpk object at <paramref name="at"/>. When the level already has the object,
    /// the new one takes the first record's flags and sub-chunks (moved); otherwise a plain record (flags 0).
    /// </summary>
    public RfcPlacement AddPlacement(string objlibName, Matrix4x4 at)
    {
        if (!Name16.IsValid(objlibName, out var problem))
            throw new ArgumentException(problem);
        var name = Name16.From(objlibName);
        var like = Placements.FirstOrDefault(p => p.Name.Text.Equals(objlibName, StringComparison.OrdinalIgnoreCase));
        var p = like != null ? CopyPlacement(like, at) : new RfcPlacement { Name = name, LocalMatrix = at };
        var list = PlacementList ?? CreatePlacements();
        Do(new ListEdit(p, list.Count, add: true, $"Добавить «{objlibName}»"));
        return p;
    }

    /// <summary>
    /// A new object of the level's database: an instance of template <paramref name="reference"/> (with its base bits), its
    /// moving parts where <paramref name="poses"/> put them (none — as the model has them: a door stands half open).
    /// </summary>
    public RfcObjectInstance AddInstance(uint reference, Matrix4x4 at, string what, IEnumerable<RfcRawChunk>? poses = null)
    {
        var db = File.ObjectDb ?? throw new InvalidOperationException("В уровне нет базы объектов (блок 0xDBC0): объекты базы ставить некуда");
        var i = new RfcObjectInstance { Ref = reference, LocalMatrix = at };
        i.SubChunks.AddRange(poses ?? []);
        Do(new ListEdit(i, db.Instances.Count, add: true, $"Добавить «{what}»"));
        return i;
    }

    /// <summary>
    /// A new object with a template of its own: <paramref name="record"/> goes after the last of the level's templates
    /// (index kind <paramref name="indexKind"/>) and an object of it stands at <paramref name="at"/> — one edit (one Ctrl+Z).
    /// </summary>
    public RfcObjectInstance AddTemplateInstance(byte[] record, uint indexKind, Matrix4x4 at, string what)
    {
        var db = File.ObjectDb ?? throw new InvalidOperationException("В уровне нет базы объектов (блок 0xDBC0): объекты базы ставить некуда");
        var chunk = db.SubChunks.FirstOrDefault(c => c.Type == RfcChunkTypes.ObjectTemplates)
                    ?? throw new InvalidOperationException("В уровне нет своих шаблонов (блок 0xDBDB)");
        var before = chunk.Data;
        uint id = Levels.LevelTemplates.NextId(before);
        var after = Levels.LevelTemplates.Add(before, id, indexKind, record);
        uint reference = RfcObjectInstance.LevelTemplateBit | id;
        var i = new RfcObjectInstance { Ref = reference, LocalMatrix = at };
        string text = $"Добавить «{what}»";
        Batch(text, () =>
        {
            // the template first: the object never shows without it
            Do(new TableEdit(before, after, text));
            Do(new ListEdit(i, db.Instances.Count, add: true, text));
        });
        return i;
    }

    /// <summary>
    /// A new creature of the level's creature base (template <paramref name="template"/>) standing at
    /// <paramref name="at"/>, turned by <paramref name="yaw"/> (a plain record, as the kit's start room writes it).
    /// </summary>
    public RfcCreature AddCreature(uint template, Vector3 at, float yaw, string what)
    {
        var list = _creatures?.Creatures ?? throw new InvalidOperationException("В уровне нет базы существ (блок 0xCAC00001): существ ставить некуда");
        var c = RfcCreature.Plain(template, at, yaw);
        AddWithRecord(c, list.Count, $"Добавить «{what}»");
        return c;
    }

    /// <summary>A creature comes into the level with a record nobody else has (<see cref="CreatureRecords"/>): one edit.</summary>
    private void AddWithRecord(RfcCreature c, int at, string text)
    {
        if (!c.FromLevelBase || !_creatures!.Creatures.Any(x => x.FromLevelBase && x.Template == c.Template) || CreatureBase?.Contains(c.Template) != true)
        {
            Do(new ListEdit(c, at, add: true, text));
            return;
        }
        Batch(text, () =>
        {
            Do(new ListEdit(c, at, add: true, text));
            OwnTemplate(c, text);
        });
    }

    /// <summary>A copy of a record at <paramref name="at"/>, put at the end of its list.</summary>
    public object Duplicate(object record, Matrix4x4 at)
    {
        Require(record);
        if (record is LevelStart)
            throw new InvalidOperationException("Персонаж игрока один — копии у него нет. Другие существа — в библиотеке слева.");
        object copy = record switch
        {
            RfcPlacement p => CopyPlacement(p, at),
            RfcObjectInstance i => CopyInstance(i, at),
            RfcCreature c => CopyCreature(c, at),
            RfcNode n => LevelLight.CopyNode(n, at.Translation),
            _ => throw new ArgumentException($"Не запись уровня: {record}"),
        };
        int end = record switch
        {
            RfcPlacement => PlacementList!.Count,
            RfcCreature => _creatures!.Creatures.Count,
            RfcNode => NodeList!.Count,
            _ => File.ObjectDb!.Instances.Count,
        };
        if (copy is RfcCreature creature)
            AddWithRecord(creature, end, $"Копия «{Describe(record)}»");
        else
            Do(new ListEdit(copy, end, add: true, $"Копия «{Describe(record)}»"));
        return copy;
    }

    public void Undo()
    {
        if (_done.Count == 0)
            return;
        var e = _done[^1];
        _done.RemoveAt(_done.Count - 1);
        _undone.Add(e);
        Publish(e.Apply(this, undo: true));
    }

    public void Redo()
    {
        if (_undone.Count == 0)
            return;
        var e = _undone[^1];
        _undone.RemoveAt(_undone.Count - 1);
        _done.Add(e);
        Publish(e.Apply(this, undo: false));
    }

    /// <summary>
    /// A change beside the level's file — a model of the project the level uses (0.9.48) — in the same history: one Ctrl+Z
    /// takes it back in its turn. <paramref name="apply"/> is called at once with false (true — undo).
    /// </summary>
    public void Beside(string text, Action<bool> apply) => Do(new BesideEdit(apply, text));

    private void Do(LevelEdit e)
    {
        if (_batch != null)
        {
            _batch.Add(e);
            Publish(e.Apply(this, undo: false));
            return;
        }
        Push(e);
        Publish(e.Apply(this, undo: false));
    }

    private void Push(LevelEdit e)
    {
        // a redo branch thrown away: if the saved state lay on it, it can no longer be reached by undo
        if (_savedDepth > _done.Count)
        {
            _savedLost = Dirty;
            _savedDepth = _done.Count;
        }
        _undone.Clear();
        _done.Add(e);
    }

    /// <summary>
    /// Several edits as one (the selection of many objects moved, turned, copied, removed): the edits
    /// <paramref name="body"/> makes go into the history as one step with <paramref name="text"/> — one Ctrl+Z undoes
    /// them all. An edit refused inside (an exception) leaves the ones made before it in the step. A batch inside a
    /// batch is part of the outer one.
    /// </summary>
    public void Batch(string text, Action body)
    {
        if (_batch != null)
        {
            body();
            return;
        }
        var edits = new List<LevelEdit>();
        _batch = edits;
        try
        {
            body();
        }
        finally
        {
            _batch = null;
            if (edits.Count > 0)
                Push(new BatchEdit(edits, text));
        }
    }

    private void Publish(IReadOnlyList<LevelChange> changes)
    {
        Version++;
        Changed?.Invoke(changes);
    }

    private void Require(object record)
    {
        if (!Contains(record))
            throw new ArgumentException($"Записи нет в уровне: {record}");
    }

    private List<RfcPlacement> CreatePlacements()
    {
        // as LevelScene.Export: before the object base, where the other levels have it
        var chunk = new RfcPlacementsChunk();
        int at = File.Chunks.FindIndex(c => c.Type is RfcChunkTypes.ObjectDb or RfcChunkTypes.Environment);
        File.Chunks.Insert(at < 0 ? File.Chunks.Count : at, chunk);
        Log.Warn("level", $"{Source}: в уровне не было блока расстановки — добавлен новый (не проверено в игре)");
        return chunk.Items;
    }

    /// <summary>The level's nodes, the chunk put into the file first when it is not there.</summary>
    private List<RfcNode> EnsureNodes()
    {
        if (NodeList is { } nodes)
            return nodes;
        _nodesChunk ??= new RfcNodesChunk();
        // where the game's levels have it: 3DED, BA00, 3D000000, 3DE10000, DBC0, CAC00001, EC00DC00
        int at = File.Chunks.FindIndex(c => c.Type is RfcChunkTypes.Placements or RfcChunkTypes.ObjectDb or LevelCreatures.Chunk or RfcChunkTypes.Environment);
        File.Chunks.Insert(at < 0 ? File.Chunks.Count : at, _nodesChunk);
        return _nodesChunk.Nodes;
    }

    /// <summary>A node goes in at <paramref name="index"/>; the node numbers (parent, reference) of the nodes after it follow.</summary>
    private void InsertNode(RfcNode node, int index)
    {
        var nodes = EnsureNodes();
        index = Math.Min(index, nodes.Count);
        foreach (var n in nodes)
        {
            if (n.Parent > index)
                n.Parent++;
            if (n.Ref > index)
                n.Ref++;
        }
        nodes.Insert(index, node);
    }

    /// <summary>A node goes out; the node numbers (parent, reference) of the nodes after it follow; an emptied chunk leaves the file.</summary>
    private void RemoveNode(RfcNode node)
    {
        var chunk = File.Chunks.OfType<RfcNodesChunk>().First(c => c.Nodes.Contains(node));
        int index = chunk.Nodes.IndexOf(node);
        chunk.Nodes.RemoveAt(index);
        foreach (var n in chunk.Nodes)
        {
            if (n.Parent > index + 1)
                n.Parent--;
            if (n.Ref > index + 1)
                n.Ref--;
        }
        if (chunk.Nodes.Count == 0)
        {
            _nodesChunk = chunk;
            File.Chunks.Remove(chunk);
        }
    }

    public static RfcPlacement CopyPlacement(RfcPlacement p, Matrix4x4 at)
    {
        var copy = new RfcPlacement { Flags = p.Flags, Name = p.Name, Unknown68 = p.Unknown68, Unknown72 = p.Unknown72, LocalMatrix = at };
        copy.SubChunks.AddRange(TestFacilityLevel.MovePoses(p.SubChunks, Delta(p.LocalMatrix, at)));
        return copy;
    }

    public static RfcObjectInstance CopyInstance(RfcObjectInstance i, Matrix4x4 at)
    {
        var copy = new RfcObjectInstance
        {
            Ref = i.Ref, Variant = i.Variant, Flags = i.Flags, Key = i.Key, Field190 = i.Field190, LocalMatrix = at,
        };
        copy.SubChunks.AddRange(TestFacilityLevel.MovePoses(i.SubChunks, Delta(i.LocalMatrix, at)));
        return copy;
    }

    private static RfcCreature CopyCreature(RfcCreature c, Matrix4x4 at)
    {
        var copy = c.Copy();
        copy.SetMatrix(at);
        return copy;
    }

    /// <summary>The creature chunk takes the records as they are now.</summary>
    private void SyncCreatures()
    {
        if (_creatures == null || _creatureRaw == null)
            return;
        int at = File.Chunks.IndexOf(_creatureRaw);
        _creatureRaw = new RfcRawTopChunk(new RfcRawChunk(LevelCreatures.Chunk, _creatures.Write()));
        File.Chunks[at] = _creatureRaw;
    }

    /// <summary>The move from one matrix to another, row vectors: from · delta = to.</summary>
    public static Matrix4x4 Delta(Matrix4x4 from, Matrix4x4 to) =>
        (Matrix4x4.Invert(from, out var inverse) ? inverse : Matrix4x4.Identity) * to;

    /// <summary>What the texts of the edits call a record (the editor gives the game's names); null — its own name.</summary>
    public Func<object, string?>? Names { get; set; }

    private string Describe(object record) => Names?.Invoke(record) ?? record switch
    {
        RfcPlacement p => p.Name.Text,
        RfcObjectInstance i => $"объект шаблона {i.TemplateId}",
        RfcCreature c => $"существо шаблона {c.Template}",
        RfcNode => "свет",
        LevelStart => "персонаж",
        _ => "?",
    };

    // ---------------------------------------------------------------- edit steps

    /// <summary>The matrix and the sub-chunks of a record, kept exactly for undo.</summary>
    private sealed record RecordState(float[] Matrix, List<RfcRawChunk> SubChunks)
    {
        public static RecordState Of(object record) => record switch
        {
            RfcPlacement p => new RecordState((float[])p.Matrix.Clone(), p.SubChunks.ToList()),
            RfcObjectInstance i => new RecordState((float[])i.Matrix.Clone(), i.SubChunks.ToList()),
            RfcNode n => new RecordState((float[])n.Matrix.Clone(), n.SubChunks.ToList()),
            _ => throw new ArgumentException($"Не запись уровня: {record}"),
        };

        public RecordState MovedTo(object record, Matrix4x4 to)
        {
            var matrix = RfcMatrix.FromMatrix(to);
            var from = RfcMatrix.ToMatrix(Matrix);
            return new RecordState(matrix, TestFacilityLevel.MovePoses(SubChunks, Delta(from, to)));
        }

        public bool SameAs(RecordState other) => Matrix.AsSpan().SequenceEqual(other.Matrix);

        public void Put(object record)
        {
            switch (record)
            {
                case RfcPlacement p:
                    p.Matrix = (float[])Matrix.Clone();
                    p.SubChunks.Clear();
                    p.SubChunks.AddRange(SubChunks);
                    break;
                case RfcObjectInstance i:
                    i.Matrix = (float[])Matrix.Clone();
                    i.SubChunks.Clear();
                    i.SubChunks.AddRange(SubChunks);
                    break;
                case RfcNode n:
                    n.Matrix = (float[])Matrix.Clone();
                    n.SubChunks.Clear();
                    n.SubChunks.AddRange(SubChunks);
                    break;
            }
        }
    }

    private abstract class LevelEdit(string text)
    {
        public string Text { get; } = text;
        /// <summary>What it changed must be saved with the level.</summary>
        public virtual bool Counts => true;
        public abstract IReadOnlyList<LevelChange> Apply(LevelDocument d, bool undo);
    }

    /// <summary>The character's place before and after (<see cref="Start"/>).</summary>
    private sealed class StartEdit(LevelStart start, StandPlace before, StandPlace after, string text) : LevelEdit(text)
    {
        public override bool Counts => false;

        public override IReadOnlyList<LevelChange> Apply(LevelDocument d, bool undo)
        {
            start.Put(undo ? before : after);
            return [new LevelChange(start, LevelChangeKind.Moved)];
        }
    }

    /// <summary>The player's character before and after (<see cref="Hero"/>): the project keeps him, not the level.</summary>
    private sealed class HeroEdit(LevelHero hero, byte[] before, byte[] after, string text) : LevelEdit(text)
    {
        public override bool Counts => false;

        public override IReadOnlyList<LevelChange> Apply(LevelDocument d, bool undo)
        {
            hero.Put(undo ? before : after);
            return [new LevelChange(hero, LevelChangeKind.Template)];
        }
    }

    /// <summary>Edits made as one (<see cref="Batch"/>): undone from the last, redone from the first.</summary>
    private sealed class BatchEdit(IReadOnlyList<LevelEdit> edits, string text) : LevelEdit(text)
    {
        public override bool Counts => edits.Any(e => e.Counts);

        public override IReadOnlyList<LevelChange> Apply(LevelDocument d, bool undo)
        {
            var changes = new List<LevelChange>();
            for (int k = 0; k < edits.Count; k++)
                changes.AddRange(edits[undo ? edits.Count - 1 - k : k].Apply(d, undo));
            return changes;
        }
    }

    /// <summary>What <see cref="Beside"/> makes: the level's own bytes stay.</summary>
    private sealed class BesideEdit(Action<bool> apply, string text) : LevelEdit(text)
    {
        public override IReadOnlyList<LevelChange> Apply(LevelDocument d, bool undo)
        {
            apply(undo);
            return [];
        }
    }

    private sealed class MoveEdit(object record, RecordState before, RecordState after, string text) : LevelEdit(text)
    {
        public override IReadOnlyList<LevelChange> Apply(LevelDocument d, bool undo)
        {
            (undo ? before : after).Put(record);
            return [new LevelChange(record, LevelChangeKind.Moved)];
        }
    }

    /// <summary>The grid's three arrays before and after.</summary>
    private sealed class GridEdit(RfcGridChunk grid, GridState before, GridState after, string text) : LevelEdit(text)
    {
        public override IReadOnlyList<LevelChange> Apply(LevelDocument d, bool undo)
        {
            (undo ? before : after).Put(grid);
            return [new LevelChange(grid, LevelChangeKind.Moved)];
        }
    }

    /// <summary>A stroke over the ground: its tiles before and after; the view draws those of the change anew.</summary>
    private sealed class GroundEdit(Ground ground, GroundChange change, string text) : LevelEdit(text)
    {
        /// <summary>The brush has made it already: at the first time there is nothing to put.</summary>
        private bool _made = true;

        public override IReadOnlyList<LevelChange> Apply(LevelDocument d, bool undo)
        {
            if (!_made || undo)
                change.Put(ground, undo);
            _made = false;
            return [new LevelChange(change, LevelChangeKind.Moved)];
        }
    }

    private sealed class GroundPaletteEdit(Ground ground, string before, string after, string text) : LevelEdit(text)
    {
        public override IReadOnlyList<LevelChange> Apply(LevelDocument d, bool undo)
        {
            ground.File.Palette = undo ? before : after;
            return [new LevelChange(ground, LevelChangeKind.Template)];
        }
    }

    /// <summary>A creature's bytes before and after (its place and turn).</summary>
    private sealed class CreatureEdit(RfcCreature creature, byte[] before, byte[] after, string text) : LevelEdit(text)
    {
        public override IReadOnlyList<LevelChange> Apply(LevelDocument d, bool undo)
        {
            creature.Restore(undo ? before : after);
            d.SyncCreatures();
            return [new LevelChange(creature, LevelChangeKind.Moved)];
        }
    }

    /// <summary>The level's templates and an object's reference before and after.</summary>
    private sealed class TemplateEdit(RfcObjectInstance inst, byte[] before, byte[] after, uint refBefore, uint refAfter, string text)
        : LevelEdit(text)
    {
        public override IReadOnlyList<LevelChange> Apply(LevelDocument d, bool undo)
        {
            d.File.ObjectDb!.SubChunks.First(c => c.Type == RfcChunkTypes.ObjectTemplates).Data = undo ? before : after;
            inst.Ref = undo ? refBefore : refAfter;
            return [new LevelChange(inst, LevelChangeKind.Template)];
        }
    }

    /// <summary>The level's templates before and after (a template added for an object added with it).</summary>
    private sealed class TableEdit(byte[] before, byte[] after, string text) : LevelEdit(text)
    {
        public override IReadOnlyList<LevelChange> Apply(LevelDocument d, bool undo)
        {
            d.File.ObjectDb!.SubChunks.First(c => c.Type == RfcChunkTypes.ObjectTemplates).Data = undo ? before : after;
            return [];
        }
    }

    /// <summary>The level's templates before and after a change of a thing one creature has.</summary>
    private sealed class ThingEdit(RfcCreature creature, byte[] before, byte[] after, string text) : LevelEdit(text)
    {
        public override IReadOnlyList<LevelChange> Apply(LevelDocument d, bool undo)
        {
            d.File.ObjectDb!.SubChunks.First(c => c.Type == RfcChunkTypes.ObjectTemplates).Data = undo ? before : after;
            return [new LevelChange(creature, LevelChangeKind.Template)];
        }
    }

    /// <summary>The level's templates and the references of several objects before and after.</summary>
    private sealed class TemplatesEdit(RfcObjectInstance subject, byte[] before, byte[] after, List<(RfcObjectInstance Inst, uint Before, uint After)> refs, string text)
        : LevelEdit(text)
    {
        public override IReadOnlyList<LevelChange> Apply(LevelDocument d, bool undo)
        {
            d.File.ObjectDb!.SubChunks.First(c => c.Type == RfcChunkTypes.ObjectTemplates).Data = undo ? before : after;
            foreach (var (inst, b, a) in refs)
                inst.Ref = undo ? b : a;
            return refs.Select(r => r.Inst).Prepend(subject).Distinct(ReferenceEqualityComparer.Instance)
                .Select(i => new LevelChange(i!, LevelChangeKind.Template)).ToList();
        }
    }

    /// <summary>A light's data and node radius before and after.</summary>
    private sealed class LightEdit(RfcNode light, byte[] before, float radiusBefore, byte[] after, float radiusAfter, string text) : LevelEdit(text)
    {
        public override IReadOnlyList<LevelChange> Apply(LevelDocument d, bool undo)
        {
            light.TypeData = undo ? before : after;
            light.Radius = undo ? radiusBefore : radiusAfter;
            return [new LevelChange(light, LevelChangeKind.Moved)];
        }
    }

    /// <summary>The poses of an object's parts before and after.</summary>
    private sealed class PosesEdit(RfcObjectInstance inst, List<RfcRawChunk> before, List<RfcRawChunk> after, string text) : LevelEdit(text)
    {
        public override IReadOnlyList<LevelChange> Apply(LevelDocument d, bool undo)
        {
            inst.SubChunks.Clear();
            inst.SubChunks.AddRange(undo ? before : after);
            return [new LevelChange(inst, LevelChangeKind.Parts)];
        }
    }

    private sealed class VariantEdit(RfcObjectInstance inst, uint before, uint after, string text) : LevelEdit(text)
    {
        public override IReadOnlyList<LevelChange> Apply(LevelDocument d, bool undo)
        {
            inst.Variant = undo ? before : after;
            return [new LevelChange(inst, LevelChangeKind.Moved)];
        }
    }

    /// <summary>The creature base and a creature's bytes before and after (a template of its own).</summary>
    private sealed class CreatureBaseEdit(RfcCreature creature, byte[] headBefore, byte[] headAfter, byte[] before, byte[] after, string text)
        : LevelEdit(text)
    {
        public override IReadOnlyList<LevelChange> Apply(LevelDocument d, bool undo)
        {
            d._creatures!.Head = undo ? headBefore : headAfter;
            creature.Restore(undo ? before : after);
            d.SyncCreatures();
            return [new LevelChange(creature, LevelChangeKind.Moved)];
        }
    }

    /// <summary>Adding a record at an index of its list, or removing it from there.</summary>
    private sealed class ListEdit(object record, int index, bool add, string text) : LevelEdit(text)
    {
        public override IReadOnlyList<LevelChange> Apply(LevelDocument d, bool undo)
        {
            bool insert = add != undo;
            switch (record)
            {
                case RfcPlacement p:
                {
                    var list = d.PlacementList ?? d.CreatePlacements();
                    if (insert)
                        list.Insert(Math.Min(index, list.Count), p);
                    else
                        list.Remove(p);
                    break;
                }
                case RfcObjectInstance i:
                {
                    var list = d.File.ObjectDb!.Instances;
                    if (insert)
                        list.Insert(Math.Min(index, list.Count), i);
                    else
                        list.Remove(i);
                    break;
                }
                case RfcCreature c:
                {
                    var list = d._creatures!.Creatures;
                    if (insert)
                        list.Insert(Math.Min(index, list.Count), c);
                    else
                        list.Remove(c);
                    d.SyncCreatures();
                    break;
                }
                case RfcNode n:
                    if (insert)
                        d.InsertNode(n, index);
                    else
                        d.RemoveNode(n);
                    break;
            }
            return [new LevelChange(record, insert ? LevelChangeKind.Added : LevelChangeKind.Removed)];
        }
    }
}
