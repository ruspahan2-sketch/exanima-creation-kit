using System.Buffers.Binary;
using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;

namespace Eck.Core.Levels;

/// <param name="Creatures">Four zombies of exanima01's creature base in the arena (zone B).</param>
/// <param name="Lights">
/// exanima01's "Omni Light" nodes: its light over the story start stays where it is (zone E), copies of one of its
/// room lights hang over the hall, the arena, the mechanisms (0.9.50: it was dark there) and the test room.
/// </param>
/// <param name="Seed">Picks the floor tile variants.</param>
public sealed record TestFacilityOptions(bool Creatures = true, bool Lights = true, int Seed = 5);

/// <summary>A zone of the test level: its letter, title, what it checks and its cells.</summary>
public sealed record FacilityZone(string Code, string Title, string Purpose, GridRoom Room);

/// <summary>One thing the builder put into the level (for the plan, the editor and the tests).</summary>
public sealed record FacilityItem(string Zone, string Kind, string What, Vector3 Position);

/// <summary>
/// "Creation Kit — Systems Test Facility": the kit's test level, five rooms on exanima01's grid (32 × 40 cells) with
/// exanima01's walls and floors (GEWS_UWA01, GEFS_UWA01). In a test copy it takes the place of exanima01, so "New
/// game" begins in zone E (<see cref="StoryStart"/>). Everything in it is the game's own: furniture records as
/// exanima01 has them, the doors, the portcullis with its lever, the key, the chest and the triggers as exanima01's
/// objects (moved together with the level-space poses of their parts), creatures of exanima01's creature base, items
/// of objdb.rdb. What each zone checks: <see cref="Zones"/>; the plan: test_levels/systems_test_facility/README.md.
/// </summary>
public sealed class TestFacilityLevel
{
    public const string Title = "Creation Kit — Systems Test Facility";
    public const string WallSet = "GEWS_UWA01";
    public const string FloorSet = "GEFS_UWA01";

    /// <summary>
    /// exanima01's own templates the level uses. The portcullis and its lever point at each other (the portcullis's
    /// door part names the lever as its key, the lever's operative part names the portcullis), the door to the test
    /// room is locked and its door part names the key T117 (docs/ENTITY_SYSTEM.md).
    /// </summary>
    public const uint PortcullisTemplate = 100, LeverTemplate = 105, LockedDoorTemplate = 131, KeyTemplate = 117,
        ChestTemplate = 25, CheckpointTemplate = 426, MemoryTemplate = 2723;

    /// <summary>objdb.rdb "Door UW01A": its door part has flags 0 and no key — a plain door.</summary>
    public const uint PlainDoorTemplate = 221;

    /// <summary>Door instance variant bit 0: the door starts locked (the game reads +0x604 = variant &amp; 1).</summary>
    public const uint GateLocked = 1;

    /// <summary>
    /// The faces of GEWS_UWA01 walls and doorway pieces stand 75 inside the cell border, as GEWS_UWA02's do in the
    /// main menu room [measured on the geometry: test Holders_hang_on_the_wall_faces], so the menu's holder and torch
    /// hang on them as they are (76 inside, 232 high).
    /// </summary>
    public const float WallFaceInset = 75f;

    public const uint PoseChunk = 0x3DE0ECAC;
    private const int PoseHeader = 16 + 4, PoseSize = PoseHeader + 48;

    private static readonly RfcGridChunk Cells = new() { Width = StoryStart.GridWidth, Height = StoryStart.GridHeight };

    public static readonly FacilityZone Hall = new("A", "Главный зал",
        "факелы в держателях, столы и лавки, броня на полу, точка сохранения; рычаг решётки зоны C; двери в B и D",
        new GridRoom("A", 23, 24, 5, 5));

    public static readonly FacilityZone Arena = new("B", "Арена",
        "бой: четыре зомби из базы существ exanima01, щиты и оружие у входа; обычная дверь из зала",
        new GridRoom("B", 23, 19, 5, 5));

    public static readonly FacilityZone Mechanisms = new("C", "Механизмы",
        "решётка, которую поднимает рычаг в зале; сундук; ключ от двери зоны D",
        new GridRoom("C", 24, 29, 3, 3));

    public static readonly FacilityZone Lab = new("D", "Испытательная",
        "запертая дверь (ключ из C); бочки двух видов расстановки, ящики, мешок, ведро, посуда — физика; " +
        "свет: факелы и «Omni Light»; триггер воспоминания",
        new GridRoom("D", 18, 24, 5, 5));

    public static readonly FacilityZone Spawn = new("E", "Точка появления",
        "здесь начинается новая игра: персонаж, факелы, оружие и щиты на полу (как в стартовой комнате)",
        new GridRoom("E", StartRoomLevel.FirstColumn, StartRoomLevel.FirstRow, StartRoomLevel.Columns, StartRoomLevel.Rows));

    public static IReadOnlyList<FacilityZone> Zones { get; } = [Hall, Arena, Mechanisms, Lab, Spawn];

    /// <summary>E → A: an open doorway.</summary>
    public static readonly GridDoorway SpawnArch = new(27, 26, 3);
    /// <summary>A → B: the plain door, in the hall's cell.</summary>
    public static readonly GridDoorway ArenaDoor = new(25, 24, 0);
    /// <summary>A → C: the portcullis in C's cell (doorway piece 1, as under exanima01's portcullis), the lever in A.</summary>
    public static readonly GridDoorway Gate = new(25, 29, 0, 1);
    /// <summary>A → D: the locked door, in the hall's cell.</summary>
    public static readonly GridDoorway LabDoor = new(23, 26, 1);

    public static IReadOnlyList<GridDoorway> Doorways { get; } = [SpawnArch, ArenaDoor, Gate, LabDoor];

    /// <summary>Wall torches: the cell and the side of the cell its wall is on (0 −Z, 1 −X, 2 +Z, 3 +X).</summary>
    private static readonly (string Zone, int Column, int Row, int Side)[] Torches =
    [
        ("E", 29, 25, 0), ("E", 29, 27, 2), ("E", 30, 26, 3), ("E", 28, 25, 1),
        ("A", 24, 24, 0), ("A", 26, 24, 0), ("A", 24, 28, 2), ("A", 26, 28, 2),
        ("A", 23, 25, 1), ("A", 23, 27, 1), ("A", 27, 25, 3), ("A", 27, 27, 3),
        ("B", 24, 19, 0), ("B", 26, 19, 0), ("B", 23, 21, 1), ("B", 27, 21, 3),
        ("C", 24, 30, 1), ("C", 26, 30, 3), ("C", 25, 31, 2),
        ("D", 18, 25, 1), ("D", 18, 27, 1), ("D", 20, 24, 0), ("D", 20, 28, 2),
    ];

    /// <summary>
    /// Furniture: exanima01's first upright record of the name — its flags (or <c>Flags</c>), sub-chunks and height
    /// above the floor — turned by <c>Yaw</c> degrees and put at (x, z).
    /// </summary>
    private static readonly (string Zone, string Name, float X, float Z, float Yaw, uint? Flags)[] Furniture =
    [
        ("A", "table_m_re a", 5000, 3300, 0, null),
        ("A", "bench b01", 5000, 3110, 0, null),
        ("A", "bench b01", 5000, 3490, 180, null),
        ("A", "table_m_re a", 5000, 4500, 90, null),
        ("A", "chair a", 4800, 4500, 90, null),
        ("A", "chair a", 5200, 4500, -90, null),
        ("A", "stool a", 6400, 4650, 0, null),
        ("A", "stool a", 6620, 4450, 30, null),
        ("A", "barrel wdo1 a02", 4560, 2760, 0, null),
        ("B", "cratesmall a", 4620, 2240, 15, null),
        ("B", "cratesmall a", 6780, 2240, -10, null),
        ("C", "barrel wdo1 a02", 5240, 6960, 0, null),
        ("C", "barrel wdo1 a02", 6160, 6960, 40, null),
        // D: a barrel with placement flags 0 and one with 0x80000 (half of exanima01's barrels, all of them lying on
        // barrel stands; meaning not known), crates, a sack, a bucket
        ("D", "barrel wdo1 a02", 2100, 3200, 0, 0u),
        ("D", "barrel wdo1 a02", 2400, 3200, 0, 0x80000u),
        ("D", "cratesmall a", 2100, 4600, 0, null),
        ("D", "cratesmall a", 2400, 4650, 25, null),
        ("D", "sack a", 3300, 4650, 0, null),
        ("D", "bucket wod a01", 3000, 4700, 0, null),
    ];

    /// <summary>Items of objdb.rdb with a model of their own (Objects.rpk); long ones lie on their flat side.</summary>
    private static readonly (string Zone, uint Template, Vector3 At, float TiltX, float Yaw)[] Items =
    [
        ("A", 1, new Vector3(6200, 10, 3150), 0, 0),      // Breastplate A
        ("A", 3, new Vector3(6420, 10, 3150), 0, 30),     // Helm F B
        ("A", 4, new Vector3(6640, 10, 3150), 0, -20),    // Boots Ltr A
        ("A", 10, new Vector3(6250, 10, 3430), 0, 10),    // Mail Shirt SS A
        ("A", 149, new Vector3(6520, 10, 3430), 0, -15),  // Gambeson AB
        ("B", 15, new Vector3(5150, 6, 1950), 0, 20),     // RoundShield R01
        ("B", 36, new Vector3(6250, 6, 1950), 0, -20),    // SquareShield A
        ("B", 68, new Vector3(4900, 12, 1650), 90, 60),   // Ogre SpkClub
        ("B", 231, new Vector3(6500, 8, 1650), 90, -60),  // MetalStake B
        ("D", 109, new Vector3(3300, 15, 3000), 0, 0),    // Bottle 03
        ("D", 110, new Vector3(3420, 15, 3000), 0, 0),    // Bottle 04
        ("D", 546, new Vector3(3300, 6, 3200), 0, 0),     // Plate Pewter A01
        ("D", 164, new Vector3(3450, 10, 3200), 0, 0),    // Terracup
        ("D", 162, new Vector3(3600, 10, 3200), 0, 0),    // TerraBowlS
    ];

    /// <summary>The arena's creatures: names in exanima01's creature base and where they stand, facing the door (+Z).</summary>
    private static readonly (string Name, float X, float Z)[] Zombies =
    [
        ("Zombie01", 4800, 0), ("zombie02", 5400, -150), ("zombie03", 6000, -150), ("zombie04", 6600, 0),
    ];

    public required RfcFile Level { get; init; }
    /// <summary>The level's database objects as the editor reads them (models, titles).</summary>
    public required IReadOnlyList<LevelObject> Objects { get; init; }
    public List<LevelCreature> Creatures { get; } = new();
    /// <summary>What was put where, zone by zone.</summary>
    public List<FacilityItem> Plan { get; } = new();
    public List<string> Notes { get; } = new();

    public RfcGridChunk Grid => Level.Grid!;

    public byte[] Write() => RfcWriter.Write(Level);

    /// <summary>
    /// The level as a change of the test copy: it takes the place of exanima01, and exanima01's ".rft" (data of the
    /// original's geometry) is left out of the copy.
    /// </summary>
    public BuiltLevel ToBuiltLevel() =>
        new("Тестовый уровень", StoryStart.Level, Write(), Objects.Count) { RemoveEntries = [StoryStart.Terrain.Entry] };

    /// <summary>Centre of a cell of exanima01's grid, on the floor.</summary>
    public static Vector3 Centre(int column, int row)
    {
        var c = Cells.CellCentre(column, row);
        return new Vector3(c.X, 0, c.Y);
    }

    /// <summary>The zone a point of the level is in (by its cell), null outside the rooms.</summary>
    public static FacilityZone? ZoneAt(Vector3 p)
    {
        int column = (int)MathF.Floor(p.X / RfcGridChunk.CellSize + Cells.Width / 2f);
        int row = (int)MathF.Floor(p.Z / RfcGridChunk.CellSize + Cells.Height / 2f);
        return Zones.FirstOrDefault(z => z.Room.Contains(column, row));
    }

    public static TestFacilityLevel Build(GameData game, LevelObjects.Globals globals, TestFacilityOptions? options = null)
    {
        options ??= new TestFacilityOptions();
        var original = game.ReadModel(StoryStart.Level);
        var source = original.ObjectDb ?? throw new InvalidDataException("В exanima01 нет базы объектов — тестовый уровень не собрать");
        var notes = new List<string>();
        var plan = new List<FacilityItem>();
        var level = new RfcFile { Version = RfcChunkTypes.VersionCurrent };
        level.Chunks.Add(RoomGrid.Plan(StoryStart.GridWidth, StoryStart.GridHeight, Zones.Select(z => z.Room).ToList(), Doorways,
            WallSet, FloorSet, options.Seed, wallVariants: 1));

        if (options.Lights)
        {
            var lights = Lights(original, plan, notes);
            if (lights.Nodes.Count > 0)
            {
                level.Chunks.Add(new RfcMaterialsChunk());
                level.Chunks.Add(lights);
            }
        }

        // exanima01's own templates (the creature base, the doors, the lever, the key point at them)
        var db = new RfcObjectDbChunk();
        var table = RdbDatabase.Parse(source.Templates!);
        var templates = source.Templates!;
        // the gate opens and shuts by itself (0.9.50): exanima01's own has no motor, its lever only unlocks it
        if (table.Record(PortcullisTemplate) is { } portcullisRecord && TemplateRecord.Part(portcullisRecord, RdbPart.Door) is { } gatePart)
            templates = LevelTemplates.Replace(templates, PortcullisTemplate, TemplateRecord.WithPart(portcullisRecord, RdbPart.Door, DoorPart.Driven(gatePart, slides: true)));
        db.SubChunks.Add(new RfcRawChunk(RfcChunkTypes.ObjectTemplates, templates));
        db.SubChunks.Add(new RfcRawChunk(RfcChunkTypes.ObjectStrings, source.Strings ?? LevelTemplates.EmptyStrings()));
        db.SubChunks.Add(new RfcRawChunk(RfcChunkTypes.ObjectInstances, []));

        var placements = new RfcPlacementsChunk();
        var (menuHolder, menuTorch) = StartRoomLevel.MenuTorchPair();
        foreach (var (zone, column, row, side) in Torches)
        {
            // the pair is made for a wall on side 3 (+X); turn it to the side, put it at the middle of that border
            var place = Quarter(side - 3) * Matrix4x4.CreateTranslation(Centre(column, row) + Outward(side) * (RfcGridChunk.CellSize / 2));
            var holder = menuHolder * place;
            placements.Items.Add(new RfcPlacement { Name = Name16.From(StartRoomLevel.HolderName), LocalMatrix = holder });
            db.Instances.Add(new RfcObjectInstance { Ref = StoryStart.TorchTemplate, LocalMatrix = menuTorch * place });
            plan.Add(new FacilityItem(zone, "свет", "факел в держателе", holder.Translation));
        }
        // the torch by the player: the copy's exe lays none of its own in this level (StartPoint.TestLevel)
        db.Instances.Add(StartRoomLevel.FloorTorch());

        foreach (var (zone, name, x, z, yaw, flags) in Furniture)
        {
            var first = original.Placements.FirstOrDefault(p => p.Name.Text.Equals(name, StringComparison.OrdinalIgnoreCase) &&
                                                                 p.LocalMatrix.M22 > 0.99f);
            if (first == null)
            {
                notes.Add($"В exanima01 нет стоящей записи «{name}» — пропущена");
                continue;
            }
            var at = Matrix4x4.CreateRotationY(yaw * MathF.PI / 180f) * Matrix4x4.CreateTranslation(x, first.LocalMatrix.M42, z);
            var copy = new RfcPlacement
            {
                Flags = flags ?? first.Flags, Name = first.Name, LocalMatrix = at, Unknown68 = first.Unknown68, Unknown72 = first.Unknown72,
            };
            copy.SubChunks.AddRange(MovePoses(first.SubChunks, Inverse(first.LocalMatrix) * at, notes, name));
            placements.Items.Add(copy);
            plan.Add(new FacilityItem(zone, "обстановка", copy.Flags == 0 ? name : $"{name} (флаги 0x{copy.Flags:X})", at.Translation));
        }

        // the plain door to the arena: objdb's "Door UW01A" as exanima01's first one stands (its leaf pose with it)
        var plain = FirstInstance(source, PlainDoorTemplate, levelTemplate: false);
        if (plain != null)
        {
            var door = MoveToDoorway(plain, Door(plain), ArenaDoor);
            db.Instances.Add(door);
            plan.Add(new FacilityItem("A", "дверь", "обычная дверь в арену (Door UW01A, без ключа)", door.Position));
        }
        else
            notes.Add($"В exanima01 нет двери шаблона {PlainDoorTemplate} — дверь в арену не поставлена");

        // the portcullis between the hall and C, and its lever: moved together, as exanima01 has them
        var portcullis = FirstInstance(source, PortcullisTemplate, levelTemplate: true);
        var lever = FirstInstance(source, LeverTemplate, levelTemplate: true);
        if (portcullis != null && lever != null)
        {
            var from = Door(portcullis);
            var gate = MoveToDoorway(portcullis, from, Gate);
            // exanima01's T100 is lowered but unlocked (variant 0, flags 0x204): a door without the motor bit 0x10
            // opens on a signal only while locked (FUN_10014e170), so its lever's first pull does nothing there.
            // Variant bit 0 = locked, as every lever-driven gate of the game has it (work/research/r2 §1.2, §1.6).
            gate.Variant |= GateLocked;
            var handle = Copy(lever, lever.LocalMatrix * Move(from, Gate), notes);
            // and that lever stands «on» there: turned «off» here, its first pull opens the gate (0.9.50, in the game)
            if (table.Model(LeverTemplate) is { Length: > 0 } leverModel && game.FindEntry(game.ItemModelPath(leverModel)) != null)
            {
                var up = LeverHandle.Pose(game.ReadModel(game.ItemModelPath(leverModel)), handle.LocalMatrix, handle.SubChunks, up: true);
                handle.SubChunks.Clear();
                handle.SubChunks.AddRange(up);
            }
            db.Instances.Add(gate);
            db.Instances.Add(handle);
            plan.Add(new FacilityItem("C", "механизм", "решётка (PortCullis UWA, T100: заперта, рычаг T105 открывает и закрывает её)", gate.Position));
            plan.Add(new FacilityItem("A", "механизм", "рычаг решётки (Lever A01, T105 → T100)", handle.Position));
        }
        else
            notes.Add("В exanima01 нет решётки T100 или рычага T105 — механизм не поставлен");

        // the locked door to the test room and its key in C
        var locked = FirstInstance(source, LockedDoorTemplate, levelTemplate: true);
        if (locked != null)
        {
            var door = MoveToDoorway(locked, Door(locked), LabDoor);
            db.Instances.Add(door);
            plan.Add(new FacilityItem("A", "дверь", "запертая дверь в испытательную (Door UW01A, T131): открывается ключом T117 — выбрать ключ, затем щёлкнуть по двери", door.Position));
        }
        else
            notes.Add("В exanima01 нет двери T131 — дверь в испытательную не поставлена");
        var key = FirstInstance(source, KeyTemplate, levelTemplate: true);
        if (key != null)
        {
            var copy = Copy(key, Turn(key.LocalMatrix) * Matrix4x4.CreateTranslation(5450, 5, 6850), notes);
            db.Instances.Add(copy);
            plan.Add(new FacilityItem("C", "ключ", "ключ от двери испытательной (Key A01, T117)", copy.Position));
        }
        var chest = FirstInstance(source, ChestTemplate, levelTemplate: true);
        if (chest != null)
        {
            // as exanima01's: about 161 from the cell centre towards the wall at its back
            var copy = Copy(chest, Quarter(2) * Matrix4x4.CreateTranslation(Centre(25, 31) + new Vector3(0, chest.Position.Y, 161)), notes);
            db.Instances.Add(copy);
            plan.Add(new FacilityItem("C", "хранилище", "сундук (Chest A03, T25)", copy.Position));
        }

        foreach (var (zone, template, at, tilt, yaw) in Items)
            AddItem(zone, template, at, tilt, yaw);
        foreach (var (template, offset, tilt, yaw) in StartRoomLevel.Loose)
            AddItem("E", template, StoryStart.Player + offset, tilt, yaw);

        // triggers: a checkpoint by the doorway from E, a memory in the middle of the test room
        AddTrigger(CheckpointTemplate, "A", "точка сохранения (CheckpointSave)", Centre(27, 26));
        AddTrigger(MemoryTemplate, "D", "воспоминание (GameEvent)", Centre(20, 26));

        level.Chunks.Add(placements);
        level.Chunks.Add(db);

        var creatures = new List<LevelCreature>();
        if (options.Creatures)
        {
            var baseChunk = LevelCreatures.BaseChunk(original);
            if (baseChunk == null)
                notes.Add("У exanima01 нет базы существ — арена без противников");
            else
            {
                foreach (var (name, x, z) in Zombies)
                {
                    uint? template = StartRoomLevel.FindCreatureTemplate(baseChunk.AsSpan(8), name);
                    if (template == null)
                    {
                        notes.Add($"В базе существ exanima01 нет «{name}» — пропущен");
                        continue;
                    }
                    // yaw like the game's records [assumption: 0 faces +Z — towards the arena's door]
                    var creature = new LevelCreature(template.Value, name, new Vector3(x, 0, z), 0f);
                    creatures.Add(creature);
                    plan.Add(new FacilityItem("B", "существо", name, creature.Position));
                }
                if (creatures.Count > 0)
                    level.Chunks.Add(LevelCreatures.Write(baseChunk, creatures));
            }
        }

        var env = original.Chunks.OfType<RfcRawTopChunk>().FirstOrDefault(c => c.Type == RfcChunkTypes.Environment);
        if (env != null)
            level.Chunks.Add(new RfcRawTopChunk(new RfcRawChunk(env.Type, env.Chunk.Data)));
        else
            notes.Add("У exanima01 нет блока окружения — уровень собран без него");

        var result = new TestFacilityLevel { Level = level, Objects = LevelObjects.Read(level, globals) };
        result.Creatures.AddRange(creatures);
        result.Plan.AddRange(plan);
        result.Notes.AddRange(notes);
        foreach (var n in notes)
            Log.Warn("facility", n);
        return result;

        void AddItem(string zone, uint template, Vector3 at, float tilt, float yaw)
        {
            if (!globals.Database.Contains(template) || string.IsNullOrEmpty(globals.Database.Model(template)))
            {
                notes.Add($"Предмет {template} не найден в базе игры — пропущен");
                return;
            }
            var turn = Matrix4x4.CreateRotationX(tilt * MathF.PI / 180f) * Matrix4x4.CreateRotationY(yaw * MathF.PI / 180f);
            db.Instances.Add(new RfcObjectInstance { Ref = template, LocalMatrix = turn * Matrix4x4.CreateTranslation(at) });
            plan.Add(new FacilityItem(zone, "предмет", globals.Database.Name(template) ?? $"шаблон {template}", at));
        }

        void AddTrigger(uint template, string zone, string what, Vector3 cell)
        {
            var trigger = FirstInstance(source, template, levelTemplate: true);
            if (trigger == null)
            {
                notes.Add($"В exanima01 нет триггера T{template} — пропущен");
                return;
            }
            var at = Turn(trigger.LocalMatrix) * Matrix4x4.CreateTranslation(cell + new Vector3(0, trigger.Position.Y, 0));
            var copy = Copy(trigger, at, notes);
            db.Instances.Add(copy);
            plan.Add(new FacilityItem(zone, "триггер", what, copy.Position));
        }
    }

    /// <summary>
    /// Light nodes of exanima01: the one over the story start where it is, and copies of its first light of radius
    /// ≥ 1000 over the middle of the hall, the arena, the mechanisms and the test room at that light's own height.
    /// </summary>
    private static RfcNodesChunk Lights(RfcFile original, List<FacilityItem> plan, List<string> notes)
    {
        var chunk = new RfcNodesChunk();
        var lights = original.Nodes.Where(n => n.ChunkType == RfcChunkTypes.NodeLight && n.Parent == 0).ToList();
        var start = lights.Where(n => Horizontal(n.LocalMatrix.Translation - StoryStart.Player) < RfcGridChunk.CellSize / 2)
            .OrderBy(n => Horizontal(n.LocalMatrix.Translation - StoryStart.Player)).FirstOrDefault();
        if (start != null)
        {
            chunk.Nodes.Add(CopyNode(start, start.LocalMatrix.Translation));
            plan.Add(new FacilityItem("E", "свет", "Omni Light над точкой появления (как в exanima01)", start.LocalMatrix.Translation));
        }
        var room = lights.FirstOrDefault(n => n.Radius >= 1000);
        if (room == null)
        {
            notes.Add("В exanima01 нет света радиуса от 1000 — залы без «Omni Light»");
            return chunk;
        }
        foreach (var zone in new[] { Hall, Arena, Mechanisms, Lab })
        {
            var r = zone.Room;
            var middle = (Centre(r.Column, r.Row) + Centre(r.Column + r.Columns - 1, r.Row + r.Rows - 1)) / 2;
            var at = middle with { Y = room.LocalMatrix.M42 };
            chunk.Nodes.Add(CopyNode(room, at));
            plan.Add(new FacilityItem(zone.Code, "свет", $"Omni Light (радиус {room.Radius:0})", at));
        }
        return chunk;

        static float Horizontal(Vector3 v) => new Vector2(v.X, v.Z).Length();
    }

    private static RfcNode CopyNode(RfcNode n, Vector3 at)
    {
        var copy = new RfcNode
        {
            ChunkType = n.ChunkType, Name = n.Name, Flags1 = n.Flags1, Flags2 = n.Flags2, Ref = n.Ref, Parent = 0,
            Matrix = (float[])n.Matrix.Clone(), BoundsHalf = n.BoundsHalf, BoundsCenter = n.BoundsCenter, Radius = n.Radius,
            Unknown190 = n.Unknown190, TypeData = (byte[])n.TypeData.Clone(), Mesh = n.Mesh,
        };
        copy.Matrix[9] = at.X;
        copy.Matrix[10] = at.Y;
        copy.Matrix[11] = at.Z;
        copy.SubChunks.AddRange(n.SubChunks.Select(c => new RfcRawChunk(c.Type, (byte[])c.Data.Clone())));
        return copy;
    }

    private static RfcObjectInstance? FirstInstance(RfcObjectDbChunk db, uint template, bool levelTemplate) =>
        db.Instances.FirstOrDefault(i => i.UsesLevelTemplate == levelTemplate && !i.UsesOtherBase && i.TemplateId == template);

    /// <summary>A door's place: doors stand at the centre of their cell, turned by side · 90° from side 0.</summary>
    private static (Vector3 Centre, int Side) Door(RfcObjectInstance door)
    {
        var p = door.Position;
        int column = (int)MathF.Floor(p.X / RfcGridChunk.CellSize + Cells.Width / 2f);
        int row = (int)MathF.Floor(p.Z / RfcGridChunk.CellSize + Cells.Height / 2f);
        return (Centre(column, row), SideOf(door.LocalMatrix));
    }

    /// <summary>The side a door's matrix turns side 0 to: round(atan2(−M13, M11) / 90°).</summary>
    public static int SideOf(Matrix4x4 m) => (int)MathF.Round(MathF.Atan2(-m.M13, m.M11) / (MathF.PI / 2)) & 3;

    private static RfcObjectInstance MoveToDoorway(RfcObjectInstance door, (Vector3 Centre, int Side) from, GridDoorway to) =>
        Copy(door, door.LocalMatrix * Move(from, to), notes: null);

    /// <summary>The rigid move that takes a door standing at (centre, side) to the doorway <paramref name="to"/>.</summary>
    private static Matrix4x4 Move((Vector3 Centre, int Side) from, GridDoorway to) =>
        Matrix4x4.CreateTranslation(-from.Centre) * Quarter(to.Side - from.Side) * Matrix4x4.CreateTranslation(Centre(to.Column, to.Row));

    /// <summary>Exact quarter turns about the vertical (the game's FUN_1001447a0): side s goes to side s + turns.</summary>
    public static Matrix4x4 Quarter(int turns) => LevelGridBuilder.SideRotation(turns & 3, Vector3.Zero);

    /// <summary>Unit step from a cell's centre towards its side.</summary>
    public static Vector3 Outward(int side) => (side & 3) switch
    {
        0 => -Vector3.UnitZ,
        1 => -Vector3.UnitX,
        2 => Vector3.UnitZ,
        _ => Vector3.UnitX,
    };

    /// <summary>The rotation part of a matrix (translation dropped).</summary>
    private static Matrix4x4 Turn(Matrix4x4 m) => m with { M41 = 0, M42 = 0, M43 = 0 };

    private static Matrix4x4 Inverse(Matrix4x4 m) => Matrix4x4.Invert(m, out var inverse) ? inverse : Matrix4x4.Identity;

    /// <summary>A copy of a database object at <paramref name="at"/>; the level-space poses of its parts move with it.</summary>
    private static RfcObjectInstance Copy(RfcObjectInstance source, Matrix4x4 at, List<string>? notes)
    {
        var copy = new RfcObjectInstance
        {
            Ref = source.Ref, Variant = source.Variant, Flags = source.Flags, Key = source.Key, Field190 = source.Field190,
            LocalMatrix = at,
        };
        copy.SubChunks.AddRange(MovePoses(source.SubChunks, Inverse(source.LocalMatrix) * at, notes, source.ToString()));
        return copy;
    }

    /// <summary>
    /// Sub-chunks of a placed object with the level-space node poses (0x3DE0ECAC {char node[16]; u32; f32 m[12];
    /// nested chunks}, docs/RESEARCH.md §4.8) moved by <paramref name="move"/> (row vectors: pose · move), nested
    /// poses too. Other sub-chunks are copied as they are.
    /// </summary>
    public static List<RfcRawChunk> MovePoses(IEnumerable<RfcRawChunk> chunks, Matrix4x4 move, List<string>? notes = null, string? what = null)
    {
        var result = new List<RfcRawChunk>();
        foreach (var c in chunks)
        {
            var data = (byte[])c.Data.Clone();
            if (c.Type == PoseChunk)
                MovePose(data, move);
            else
                notes?.Add($"{what}: подблок 0x{c.Type:X8} скопирован без сдвига");
            result.Add(new RfcRawChunk(c.Type, data));
        }
        return result;
    }

    private static void MovePose(Span<byte> data, Matrix4x4 move)
    {
        if (data.Length < PoseSize)
            return;
        var m = new float[12];
        for (int i = 0; i < 12; i++)
            m[i] = BinaryPrimitives.ReadSingleLittleEndian(data[(PoseHeader + i * 4)..]);
        var moved = RfcMatrix.FromMatrix(RfcMatrix.ToMatrix(m) * move);
        for (int i = 0; i < 12; i++)
            BinaryPrimitives.WriteSingleLittleEndian(data[(PoseHeader + i * 4)..], moved[i]);
        int pos = PoseSize;
        while (pos + 8 <= data.Length)
        {
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(data[pos..]);
            int size = BinaryPrimitives.ReadInt32LittleEndian(data[(pos + 4)..]);
            if (size < 0 || pos + 8 + size > data.Length)
                return;
            if (type == PoseChunk)
                MovePose(data.Slice(pos + 8, size), move);
            pos += 8 + size;
        }
    }
}
