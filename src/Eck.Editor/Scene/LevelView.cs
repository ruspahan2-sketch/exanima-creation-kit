using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Editor.Render;

namespace Eck.Editor.Scene;

/// <summary>
/// A level of the game in the 3D view, built the way the game builds it: walls and floors of its grid,
/// the furniture of its placements (Objlib), the objects of its database (doors, chests, items, mechanisms —
/// Objects.rpk models), trigger volumes as coloured frames, creatures with their race's body and painted skin, the level's own lights.
/// A level of the game comes with its <see cref="LevelDocument"/> (the editor's edits go there).
/// </summary>
public static class LevelView
{
    public const string Doors = "doors", Containers = "containers", Items = "items", Mechanisms = "mechanisms";
    public const string Creatures = StartRoom.OpponentLayer;
    /// <summary>The ground of the level's ".rft".</summary>
    public const string Terrain = "terrain";

    /// <summary>What the level file holds, read off the UI thread.</summary>
    public sealed record Level(AssetPath Path, RfcFile File, List<LevelObject> Objects, List<LevelCreatureRecord> Creatures)
    {
        public string Name => Title ?? System.IO.Path.GetFileNameWithoutExtension(Path.Entry);
        /// <summary>A title of its own (the kit's test level), else the file's name.</summary>
        public string? Title { get; init; }
        /// <summary>The kit's test level this is (F5 runs it), null for a level of the game.</summary>
        public TestFacilityLevel? Facility { get; init; }
        public List<RfcPlacement> Placements { get; } = File.Placements.ToList();
        /// <summary>One marker per creature: the tag of its body in the view and of its row in the list.</summary>
        public List<CreatureMarker> Markers { get; } = Creatures.Select(c => new CreatureMarker(c)).ToList();
        public GridEntry? Grid { get; } = File.Grid is { } g ? new GridEntry(g.Width, g.Height) : null;
        public IEnumerable<LevelObject> Triggers => Objects.Where(o => o.Trigger != null);
        /// <summary>Objects without anything to show: pure logic (weapons the game assembles, "@…", show by their recipe).</summary>
        public IEnumerable<LevelObject> WithoutModel => Objects.Where(o => o.Trigger == null && !Shows(o));
        public bool IsStoryStart => SamePath(Path, StoryStart.Level);
        /// <summary>The level as an editable document (its <see cref="File"/> is this one); null — shown only.</summary>
        public LevelDocument? Document { get; init; }
        /// <summary>The project's edited version it was read from; null — the game's own.</summary>
        public string? EditedFile { get; init; }
        /// <summary>The kit's start room (<see cref="LoadStartRoom"/>): edited like a level, F5 puts it in place of exanima01.</summary>
        public bool IsStartRoom { get; init; }
    }

    /// <summary>The walls and floors of the level's grid (one row of the list stands for all their pieces).</summary>
    public sealed record GridEntry(int Width, int Height)
    {
        public string Title => $"Стены и пол: сетка {Width} × {Height} клеток по {RfcGridChunk.CellSize / 100:0} м";
    }

    /// <summary>A body of many parts in the view: they all stand by one matrix and go together.</summary>
    public interface IBody
    {
        /// <summary>Where it stands now; null — it is only shown.</summary>
        Matrix4x4? Stands { get; }
        /// <summary>The matrix the body was built for (parts that arrive late stand there).</summary>
        Matrix4x4 Built { get; }
        /// <summary>The matrix the parts already in the view stand for (they move by the difference).</summary>
        Matrix4x4 Shown { get; set; }
    }

    /// <summary>
    /// A creature in the scene's list, its body in the view and its properties; with the level's document it stands
    /// for the editable record (<see cref="Record"/>: place and turn are read from there).
    /// </summary>
    public sealed class CreatureMarker(LevelCreatureRecord creature) : IBody
    {
        public Matrix4x4? Stands => Record?.Matrix;
        /// <summary>What the level said about it (the name and template follow the record's edits).</summary>
        public LevelCreatureRecord Creature { get; set; } = creature;
        /// <summary>The document's record of this creature; null — shown only.</summary>
        public RfcCreature? Record { get; set; }
        /// <summary>The record's matrix the body was built for (parts that arrive late stand there).</summary>
        public Matrix4x4 Built { get; set; } = Matrix4x4.CreateRotationY(creature.Yaw) * Matrix4x4.CreateTranslation(creature.Position);
        /// <summary>The record's matrix the parts already in the view stand for (they move by the difference).</summary>
        public Matrix4x4 Shown { get; set; } = Matrix4x4.CreateRotationY(creature.Yaw) * Matrix4x4.CreateTranslation(creature.Position);
        /// <summary>How the game paints it (race, sex, skin colour, rot) from its record in the level's creature base; null — not read.</summary>
        public CharacterLook? Look { get; set; }
        /// <summary>The things it wears (references of its record, in their order).</summary>
        public IReadOnlyList<uint> Worn { get; set; } = [];
        /// <summary>What is in its hands: two references of its record, the right hand first (0 — nothing).</summary>
        public IReadOnlyList<uint> Hands { get; set; } = [];
        /// <summary>The level's own templates its references may name (chunk 0xDBDB).</summary>
        public byte[]? LevelTemplates { get; set; }
        /// <summary>Bodies asked for so far: only the last one comes into the view (quick edits one after another).</summary>
        public int BodyVersion { get; set; }
        /// <summary>The record the body was posed from (the document's, else a copy read from the file).</summary>
        public RfcCreature? PoseRecord { get; set; }
        public Vector3 Position => Record?.Position ?? Creature.Position;
        public float Yaw => Record?.Yaw ?? Creature.Yaw;
        public string Title => Creature.Title;

        public string Details =>
            $"Существо уровня: запись {Creature.Index + 1}, шаблон {Creature.Template}" +
            (Creature.FromLevelBase ? " из базы существ уровня" : " (не из базы уровня)") +
            $", состояние 0x{Creature.State:X}. " +
            (Look is { } l ? $"Тело его расы, кожа раскрашена как в игре (оттенок {l.Tone * 100 / 65535}%, тон {l.Shade * 100 / 65535}%" +
                             (l.F90 > 0 ? $", разложение {l.F90:0.##}" : "") + (l.Female ? ", женщина" : "") + "). "
                           : "Его записи в базе существ нет: показан обычный человек. ") +
            ((PoseRecord ?? Record)?.HasPose == true ? "Лежит так, как его кости записаны в уровне. " : "Стоит в стойке игры (движение Idle). ") +
            "Одет и вооружён как в игре (вещи — в блоке «Персонаж»).";
    }

    /// <summary>
    /// Reads a level of the game — or the project's edited version of it (<paramref name="editedFile"/>) — as an
    /// editable document; a level the kit cannot write back is shown only.
    /// </summary>
    public static Level Load(GameData game, AssetPath path, LevelObjects.Globals globals, string? editedFile = null)
    {
        var data = editedFile != null ? System.IO.File.ReadAllBytes(editedFile) : game.Read(path);
        LevelDocument? doc = null;
        if (path.Inner == null)
        {
            try
            {
                doc = new LevelDocument(path, data);
            }
            catch (InvalidDataException ex)
            {
                Eck.Core.Diagnostics.Log.Warn("level", $"{path}: только просмотр — {ex.Message}");
            }
        }
        if (doc != null)
            ReadGround(game, doc, editedFile);
        var rfc = doc?.File ?? RfcReader.Parse(data);
        return new Level(path, rfc, LevelObjects.Read(rfc, globals), LevelCreatures.Read(rfc)) { Document = doc, EditedFile = editedFile };
    }

    /// <summary>
    /// The kit's start room as an editable level: the project's edited room (<paramref name="editedFile"/>) or the room
    /// as the kit builds it (<see cref="StartRoomLevel.EditableFile"/>). <paramref name="opponent"/> — with the opponent;
    /// an edited room has the creatures it has (one saved before 0.9.50 gets the opponent the launch gave it then).
    /// </summary>
    public static Level LoadStartRoom(GameData game, LevelObjects.Globals globals, string? editedFile = null, bool opponent = false)
    {
        var data = editedFile != null ? StartRoomLevel.Upgrade(game, globals, System.IO.File.ReadAllBytes(editedFile), opponent)
            : StartRoomLevel.EditableFile(game, globals, opponent);
        var doc = new LevelDocument(StartRoomLevel.ProjectSource, data);
        ReadGround(game, doc, editedFile);
        return new Level(StartRoomLevel.ProjectSource, doc.File, LevelObjects.Read(doc.File, globals), LevelCreatures.Read(doc.File))
        {
            Title = "Стартовая комната",
            IsStartRoom = true,
            Document = doc,
            EditedFile = editedFile,
        };
    }

    /// <summary>The island as an editable level (0.9.75): a file of a project (<see cref="Core.Levels.Island.IslandStore"/>), its ground beside it.</summary>
    public static Level LoadIsland(GameData game, LevelObjects.Globals globals, string file)
    {
        var doc = new LevelDocument(StartLevels.Island, System.IO.File.ReadAllBytes(file));
        ReadGround(game, doc, file);
        return new Level(StartLevels.Island, doc.File, LevelObjects.Read(doc.File, globals), LevelCreatures.Read(doc.File)) { Title = "Остров", IsStartRoom = true, Document = doc, EditedFile = file };
    }

    /// <summary>The ground of a level: the game's file and what of it the project has changed, which lies beside the project's file of the level.</summary>
    private static void ReadGround(GameData game, LevelDocument doc, string? editedFile)
    {
        var beside = editedFile == null ? null : System.IO.Path.ChangeExtension(editedFile, LevelGrounds.Extension);
        try
        {
            doc.TakeGround(LevelGrounds.Load(game, doc.Source, beside != null && System.IO.File.Exists(beside) ? System.IO.File.ReadAllBytes(beside) : null, out var file, out var problem), file);
            if (problem != null)
                Eck.Core.Diagnostics.Log.Error("level", $"Своя земля уровня {doc.Source} не прочитана: {problem}. Показана земля игры");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            Eck.Core.Diagnostics.Log.Error("level", $"Земля уровня {doc.Source} не прочитана", ex);
        }
    }

    public static bool SamePath(AssetPath a, AssetPath b) =>
        string.Equals(a.Package, b.Package, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(a.Entry, b.Entry, StringComparison.OrdinalIgnoreCase);

    /// <summary>An object the view shows: a model of its own or a weapon assembled from parts.</summary>
    public static bool Shows(LevelObject o) => o.Trigger == null && (o.HasModel || o.BuiltFromParts);

    public static string LayerOf(LevelObject o) => o.Category switch
    {
        LevelObjectKind.Door => Doors,
        LevelObjectKind.Container => Containers,
        LevelObjectKind.Mechanism => Mechanisms,
        _ => Items,
    };

    /// <summary>
    /// Body yaw for <see cref="WorldBuilder.AddCharacter"/> from a record's yaw: 0 faces +Z, the angle grows towards +X
    /// — the game reads it into the actor's +0xad4 (FUN_10025c270) and turns the body by FUN_10001cd60 whose third row,
    /// the front, is (sin, 0, cos) [VERIFIED: code].
    /// </summary>
    public static float BodyYaw(float recordYaw) => StartRoom.YawFacing(new Vector3(MathF.Sin(recordYaw), 0, MathF.Cos(recordYaw)));

    /// <summary>
    /// Where the character camera looks at in this level: the story's start point in exanima01, else the first
    /// arrival point (the game puts the player there coming from the level in its name); null — the level has none.
    /// </summary>
    public static (Vector3 Feet, float Yaw, StartRoom.Marker Who)? Start(Level level)
    {
        if (StartLevels.IsIsland(level.Path))
        {
            var beach = Core.Levels.Island.IslandLevel.Landing;
            return (new Vector3(beach.X, level.Document?.Ground?.HeightAt(beach.X, beach.Y) ?? 0, beach.Y), 0, StartRoom.Player());
        }
        if (level.IsStartRoom)
            return (StartRoom.CharacterFeet, StartRoom.CameraYaw, StartRoom.Player());
        if (level.IsStoryStart)
            return (StoryStart.Player, StartRoom.CameraYaw, new StartRoom.Marker("Персонаж (начало сюжета)",
                "Здесь новая игра ставит персонажа: начало сюжета. Передвиньте его (мышью или G) — игра по F5 начнётся с нового места; поворот — R."));
        var arrival = level.Objects.FirstOrDefault(o => o.Trigger?.Kind == TriggerKind.Arrival);
        if (arrival?.Trigger is not { } t)
            return null;
        // the volume is centred on its point; the floor of the levels is at 0 where the volume reaches it [assumption]
        var p = arrival.Position;
        float bottom = p.Y - t.Size.Y;
        var feet = new Vector3(p.X, bottom <= 0 && p.Y + t.Size.Y >= 0 ? 0 : bottom, p.Z);
        return (feet, StartRoom.CameraYaw, new StartRoom.Marker($"Персонаж ({arrival.Label.ToLowerInvariant()})",
            $"Сюда игра ставит персонажа, когда он приходит из уровня «{arrival.Name}». С этого же места начнётся игра по F5. " +
            "Передвиньте его (мышью или G) — начнётся с нового места; поворот — R. Триггер прибытия остаётся где был."));
    }

    /// <summary>The box round everything the level places (for framing it before its models arrive).</summary>
    public static (Vector3 Min, Vector3 Max)? Bounds(Level level)
    {
        var points = level.Placements.Select(p => p.LocalMatrix.Translation)
            // logic objects without a model may sit anywhere (many at the origin): only what is seen counts
            .Concat(level.Objects.Where(o => o.Trigger == null && Shows(o)).Select(o => o.Position))
            .Concat(level.Creatures.Select(c => c.Position))
            .ToList();
        if (points.Count == 0)
            return null;
        var min = points.Aggregate(Vector3.Min) - new Vector3(300);
        var max = points.Aggregate(Vector3.Max) + new Vector3(300);
        return (min, max);
    }

    /// <summary>The level a new story game starts in: exanima01, or the kit's test level built to stand in for it.</summary>
    public static bool IsStoryStart(Level level) =>
        level.Facility != null || level.IsStartRoom ||
        string.Equals(level.Path.Package, StoryStart.Level.Package, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(level.Path.Entry, StoryStart.Level.Entry, StringComparison.OrdinalIgnoreCase) && level.Path.Inner == null;

    /// <summary>Puts the level into the world; returns how many objects have no model to show.</summary>
    public static int Build(WorldBuilder b, RenderWorld world, Level level, bool triggers = true)
    {
        if (level.File.Grid is { } grid)
            b.AddGrid(grid);
        // the kit's test level has its own grid and no ground (its build leaves the original's .rft out); the start room — when the project has laid one
        if (level.Facility == null && level.File.Grid is { } cells && (level.Document == null || level.Document.Ground != null))
            b.AddGround(level.Path, cells, level.Document?.Ground, () => (level.Document?.Placements ?? level.Placements).Select(p => (p.Name.Text, p.LocalMatrix)).ToList());
        b.AddOwnMeshes(level.Path, level.File);
        foreach (var p in level.Placements)
            b.AddFurniture(p);
        b.LevelTemplates = level.File.ObjectDb?.Templates;
        // torches burn, as in the start room (the game lights a torch object by itself); assembled weapons by their parts
        foreach (var o in level.Objects)
            b.AddLevelObject(o, o.Matrix, LayerOf(o));
        // where a new game starts in exanima01 the game's code lays its burning torch; the kit's own levels have theirs
        if (IsStoryStart(level) && !Core.Playtest.StartPoint.HasStartTorchModel(level.Objects))
            b.AddTorch(StartRoom.StartTorchModel, StoryStart.TorchMatrix, tag: StartRoom.StartTorch);
        ReadLooks(level);
        foreach (var m in level.Markers)
            AddCreature(b, m);
        b.AddLevelLights(level.File);
        b.SetEnvironment(level.File);
        DrawTriggers(world, level, (LevelObject?)null, triggers);
        return level.WithoutModel.Count();
    }

    /// <summary>A creature's body: its race and skin from <see cref="CreatureMarker.Look"/>, lying when its record keeps bones.</summary>
    public static void AddCreature(WorldBuilder b, CreatureMarker m)
    {
        var (look, worn, hands, templates) = (m.Look, m.Worn, m.Hands, m.LevelTemplates);
        var record = m.Record ?? m.PoseRecord;
        int version = ++m.BodyVersion;
        b.AddCharacter(m.Position, BodyYaw(m.Yaw), m, layer: Creatures, look: _ => look, worn: g => Outfit.Of(g, worn, templates),
            lying: record is { HasPose: true } ? record : null, wanted: () => m.BodyVersion == version, held: g => Outfit.InHands(g, hands, templates));
    }

    /// <summary>
    /// The look of each creature (<see cref="CreatureMarker.Look"/>) from its template in the level's creature base,
    /// and the records to pose lying bodies from (the document's; for a level shown only, read from the file).
    /// </summary>
    public static void ReadLooks(Level level)
    {
        var creatureBase = level.Document?.CreatureBase ??
                           (LevelCreatures.BaseChunk(level.File) is { } chunk ? CreatureBase.Parse(chunk) : null);
        List<RfcCreature>? records = level.Markers.Any(m => m.Record == null) ? LevelCreatures.Records(level.File) : null;
        for (int k = 0; k < level.Markers.Count; k++)
        {
            var m = level.Markers[k];
            m.PoseRecord = m.Record ?? (records != null && records.Count == level.Markers.Count ? records[k] : null);
            m.Look = LookOf(creatureBase, m.Record?.Id ?? m.Creature.Id);
            m.Worn = WornBy(creatureBase, m.Record?.Id ?? m.Creature.Id);
            m.Hands = HandsOf(creatureBase, m.Record?.Id ?? m.Creature.Id);
            m.LevelTemplates = level.File.ObjectDb?.Templates;
        }
    }

    /// <summary>The look of a template of the level's creature base (id with bit 31 set), null — not there.</summary>
    public static CharacterLook? LookOf(CreatureBase? creatureBase, uint id) =>
        (id & 0x80000000) != 0 && (id & 0x40000000) == 0 && creatureBase?.Record(id & 0x0FFFFFFF) is { } r ? CharacterLook.Read(r) : null;

    /// <summary>What a template of the level's creature base holds: the references of its right and left hand.</summary>
    public static IReadOnlyList<uint> HandsOf(CreatureBase? creatureBase, uint id) =>
        (id & 0x80000000) != 0 && (id & 0x40000000) == 0 && creatureBase?.Record(id & 0x0FFFFFFF) is { } r && CharacterRecord.IsValid(r)
            ? [CharacterRecord.Hand(r, 0), CharacterRecord.Hand(r, 1)] : [];

    /// <summary>What a template of the level's creature base wears: the references of its record in their order.</summary>
    public static IReadOnlyList<uint> WornBy(CreatureBase? creatureBase, uint id) =>
        (id & 0x80000000) != 0 && (id & 0x40000000) == 0 && creatureBase?.Record(id & 0x0FFFFFFF) is { } r && CharacterRecord.IsValid(r) ? CharacterRecord.Worn(r) : [];

    /// <summary>The trigger frames anew: <paramref name="selected"/> white, the rest in the colour of their purpose.</summary>
    public static void DrawTriggers(RenderWorld world, Level level, LevelObject? selected, bool visible) =>
        DrawTriggers(world, level, o => selected != null && ReferenceEquals(o, selected), visible);

    /// <summary>
    /// The trigger frames anew: the <paramref name="chosen"/> ones white (a selection of many), the rest in the colour
    /// of their purpose; the <paramref name="hidden"/> ones (of a hidden own group) only when chosen.
    /// </summary>
    public static void DrawTriggers(RenderWorld world, Level level, Func<object, bool> chosen, bool visible, Func<object, bool>? hidden = null)
    {
        world.Lines.Clear();
        foreach (var o in level.Triggers)
        {
            if (chosen(o))
                AddFrame(world, TriggerCorners(o, o.Trigger!), Vector4.One);
            else if (visible && hidden?.Invoke(o) != true)
                AddFrame(world, TriggerCorners(o, o.Trigger!), TriggerColour(o.Trigger!.Kind));
        }
    }

    public static Vector4 TriggerColour(TriggerKind kind) => kind switch
    {
        TriggerKind.Exit => new Vector4(1f, 0.32f, 0.25f, 1f),
        TriggerKind.Arrival => new Vector4(0.35f, 0.92f, 0.42f, 1f),
        TriggerKind.Script => new Vector4(0.42f, 0.62f, 1f, 1f),
        TriggerKind.Memory => new Vector4(0.82f, 0.5f, 1f, 1f),
        TriggerKind.Alarm => new Vector4(1f, 0.66f, 0.2f, 1f),
        _ => new Vector4(0.75f, 0.75f, 0.75f, 1f),
    };

    /// <summary>What the colours of the trigger frames mean (for the legend).</summary>
    public static readonly (TriggerKind Kind, string Text)[] TriggerLegend =
    [
        (TriggerKind.Exit, "выход в другой уровень"),
        (TriggerKind.Arrival, "прибытие из другого уровня"),
        (TriggerKind.Script, "скрипт, контрольная точка"),
        (TriggerKind.Memory, "воспоминание"),
        (TriggerKind.Alarm, "тревога"),
        (TriggerKind.Other, "другое"),
    ];

    /// <summary>The corners of a trigger's volume in the world (its size is the half extent along each axis of its matrix).</summary>
    public static Vector3[] TriggerCorners(LevelObject o, LevelTrigger t)
    {
        var s = t.Size;
        var corners = new Vector3[8];
        for (int i = 0; i < 8; i++)
        {
            var local = new Vector3((i & 1) == 0 ? -s.X : s.X, (i & 2) == 0 ? -s.Y : s.Y, (i & 4) == 0 ? -s.Z : s.Z);
            corners[i] = Vector3.Transform(local, o.Matrix);
        }
        return corners;
    }

    /// <summary>The box round an entry of the level that may have no model in the view (a trigger, a logic object).</summary>
    public static (Vector3 Min, Vector3 Max)? BoxOf(object? entry) => entry switch
    {
        LevelObject { Trigger: { } t } o => Box(TriggerCorners(o, t)),
        LevelObject o => (o.Position - new Vector3(40), o.Position + new Vector3(40)),
        CreatureMarker m => (m.Position - new Vector3(60, 0, 60), m.Position + new Vector3(60, 190, 60)),
        RfcPlacement p => (p.LocalMatrix.Translation - new Vector3(50), p.LocalMatrix.Translation + new Vector3(50)),
        RfcNode n => (n.LocalMatrix.Translation - new Vector3(150), n.LocalMatrix.Translation + new Vector3(150)),
        _ => null,
    };

    /// <summary>The level's light nodes the view shows (also those of a level shown only), in the file's order.</summary>
    public static List<RfcNode> LightsOf(Level level)
    {
        var nodes = level.File.Nodes.ToList();
        return nodes.Where(n => n.ChunkType == RfcChunkTypes.NodeLight && LevelLight.TryRead(n, nodes) != null).ToList();
    }

    /// <summary>
    /// Marks of the level's lights over the scene (added to the trigger frames): a small star in the light's colour;
    /// the chosen one bright, with a line down to the floor and a circle of its range.
    /// </summary>
    public static void DrawLights(RenderWorld world, Level level, RfcNode? selected, bool visible) =>
        DrawLights(world, level, n => selected != null && ReferenceEquals(n, selected), visible);

    /// <summary>
    /// The marks of the level's lights, the <paramref name="isChosen"/> ones bright (a selection of many); the
    /// <paramref name="hidden"/> ones (of a hidden own group) only when chosen.
    /// </summary>
    public static void DrawLights(RenderWorld world, Level level, Func<object, bool> isChosen, bool visible, Func<object, bool>? hidden = null)
    {
        var nodes = level.File.Nodes.ToList();
        foreach (var n in nodes)
        {
            if (n.ChunkType != RfcChunkTypes.NodeLight || ((!visible || hidden?.Invoke(n) == true) && !isChosen(n)) ||
                LevelLight.TryRead(n, nodes) is not { } light)
                continue;
            var p = light.Position;
            var c = LightMarkColour(n, nodes);
            bool chosen = isChosen(n);
            var colour = chosen ? Vector4.One : c;
            float r = chosen ? 45f : 30f;
            world.Lines.Add((p - Vector3.UnitX * r, p + Vector3.UnitX * r, colour));
            world.Lines.Add((p - Vector3.UnitY * r, p + Vector3.UnitY * r, colour));
            world.Lines.Add((p - Vector3.UnitZ * r, p + Vector3.UnitZ * r, colour));
            float d = r * 0.6f;
            world.Lines.Add((p + new Vector3(-d, -d, -d), p + new Vector3(d, d, d), colour));
            world.Lines.Add((p + new Vector3(-d, -d, d), p + new Vector3(d, d, -d), colour));
            if (!chosen)
                continue;
            world.Lines.Add((p, p with { Y = 0 }, c));
            const int segments = 48;
            for (int i = 0; i < segments; i++)
            {
                float a = 2 * MathF.PI * i / segments, b = 2 * MathF.PI * (i + 1) / segments;
                world.Lines.Add((p + new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * light.Range,
                                 p + new Vector3(MathF.Cos(b), 0, MathF.Sin(b)) * light.Range, c with { W = 0.8f }));
            }
        }
    }

    /// <summary>The colour of a light's mark: its own colour, made bright enough to see (never quite the white of the chosen one).</summary>
    public static Vector4 LightMarkColour(RfcNode node, IReadOnlyList<RfcNode>? nodes = null)
    {
        if (LevelLight.TryRead(node, nodes) is not { } light)
            return Vector4.One;
        var c = light.Color;
        float max = MathF.Max(c.X, MathF.Max(c.Y, c.Z));
        c = max > 1e-4f ? c / max : Vector3.One;
        return new Vector4(Vector3.Lerp(c, Vector3.One, 0.15f), 0.9f);
    }

    private static (Vector3 Min, Vector3 Max) Box(Vector3[] points) => (points.Aggregate(Vector3.Min), points.Aggregate(Vector3.Max));

    private static void AddFrame(RenderWorld world, Vector3[] c, Vector4 colour)
    {
        int[] edges = [0, 1, 2, 3, 4, 5, 6, 7, 0, 2, 1, 3, 4, 6, 5, 7, 0, 4, 1, 5, 2, 6, 3, 7];
        for (int i = 0; i < edges.Length; i += 2)
            world.Lines.Add((c[edges[i]], c[edges[i + 1]], colour));
    }
}
