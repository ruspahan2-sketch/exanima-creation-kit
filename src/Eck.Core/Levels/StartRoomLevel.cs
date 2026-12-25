using System.Buffers.Binary;
using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;

namespace Eck.Core.Levels;

public sealed record StartRoomOptions(bool Opponent = true, int Seed = 3);

/// <summary>A creature of a level (record 0xCAC0CA00 of chunk 0xCAC00001): template of the level's creature base, place, turn.</summary>
public sealed record LevelCreature(uint Template, string Name, Vector3 Position, float YawRadians);

/// <summary>
/// The kit's start room as a game level. In a test copy it replaces exanima01, the level a new story game loads, so
/// that "New game" begins in it (<see cref="StoryStart"/>): a closed room of 3 × 3 cells (18 × 18 m) of the main
/// menu room's walls and floor round the start point; four lit torches in wall holders (holder and torch as they
/// hang in the main menu room); weapons and shields lying on the floor next to the player (objdb.rdb items with a
/// model of their own); optionally a zombie of exanima01's creature base. The editor shows the same objects.
/// </summary>
public sealed class StartRoomLevel
{
    public const string WallSet = "GEWS_UWA02";
    public const string FloorSet = "GEFS_UWA01";
    public const int Columns = 3, Rows = 3;
    public const int FirstColumn = StoryStart.StartColumn - 1, FirstRow = StoryStart.StartRow - 1;
    public const string HolderName = "torch holder a1";

    /// <summary>
    /// Model of the torches, on the walls and on the floor by the player: the game's own (template 31). Such a level must
    /// be started without the torch the game's code lays by the player (FUN_100125e00, the same template), because the
    /// game loads the first object of a model and makes later ones as copies of it (FUN_10013fb60 → FUN_1000a1990), and a
    /// copy has no physics body (+0x160 = 0) until the level code gives it one; the start code reads that body at once
    /// (EXCEPTION_ACCESS_VIOLATION at 0x100080179, caught by the game: "Unknown application error" in Exanima.log) and
    /// the rest of the start is skipped. The kit's test copy leaves that call out (<see cref="Playtest.StartPoint.TestLevel"/>),
    /// and the torch by the player is an object of the room (<see cref="FloorTorch"/>).
    /// </summary>
    public const string WallTorchModel = "TorchA02";

    /// <summary>
    /// The torch model the room had on its walls up to 0.9.49: its materials name pictures the game does not ship
    /// (trcha01*.dds), so it is drawn without them. <see cref="Upgrade"/> puts <see cref="WallTorchModel"/> in its place.
    /// </summary>
    public const string TorchWithoutTextures = "TorchA01";

    /// <summary>The lit torch on the floor by the player, where the game's code lays its own at the story's start.</summary>
    public static RfcObjectInstance FloorTorch() => new() { Ref = StoryStart.TorchTemplate, LocalMatrix = StoryStart.TorchMatrix };

    /// <summary>The level-chunk order of the game's exporter (docs/RESEARCH.md §4.4).</summary>
    private const uint CreaturesChunk = 0xCAC00001, CreatureBase = 0xCECDDB00, CreatureRecord = 0xCAC0CA00;

    /// <summary>Template of the opponent in exanima01's creature base ("Zombie01").</summary>
    public const string OpponentName = "Zombie01";

    // The east-wall torch of the main menu room (menuscene.rfc): holder = placement 0, torch = object 29 (template 31).
    // Both as stored, relative to the cell border the wall stands on (x = 600, z = the holder's).
    private static readonly float[] MenuHolder =
    [
        -0.029457619413733482f, 0.0f, 0.9995660781860352f, 0.0f, 1.0f, 0.0f, -0.9995660781860352f, 0.0f,
        -0.029457619413733482f, 523.9710083007812f, 232.01663208007812f, 41.1848030090332f,
    ];

    private static readonly float[] MenuTorch =
    [
        -0.8508358001708984f, -0.48423290252685547f, -0.20329570770263672f, -0.48955440521240234f, 0.8715837001800537f,
        -0.026043694466352463f, 0.1898021697998047f, 0.07743167877197266f, -0.9789260029792786f, 511.2784423828125f,
        230.3031768798828f, 41.59865951538086f,
    ];

    private static readonly Vector3 MenuWall = new(600f, 0f, 41.1848030090332f);

    /// <summary>
    /// Things on the floor round the player (offsets from <see cref="StoryStart.Player"/>, game units). Templates of
    /// objdb.rdb whose model is an ordinary file of Objects.rpk (not assembled from parts), so the editor shows them
    /// as they are. Long items lie on their flat side; the game's physics settles them from a few cm up.
    /// </summary>
    internal static readonly (uint Template, Vector3 Offset, float TiltX, float Yaw)[] Loose =
    [
        (1159, new Vector3(175, 12, -150), 90, 35),   // Greatsword (Sword GSF 01)
        (1008, new Vector3(-165, 8, -125), 90, -50),  // Mason's hammer (MasHam01)
        (1057, new Vector3(235, 7, 60), 90, 100),     // Rusty metal bar (MetalBarRusty A)
        (80, new Vector3(-175, 5, 150), 0, 20),       // Buckler (bucklerA)
        (59, new Vector3(160, 12, 210), 0, -30),      // Heater shield (ShieldHCG)
    ];

    /// <summary>Where the opponent stands: about 5 m from the player, towards the room's (−X, −Z) corner.</summary>
    public static readonly Vector3 OpponentOffset = new(-300, 0, -400);

    public required RfcFile Level { get; init; }
    /// <summary>The level's database objects as the editor reads them (models, titles).</summary>
    public required IReadOnlyList<LevelObject> Objects { get; init; }
    public LevelCreature? Opponent { get; init; }
    public List<string> Notes { get; } = new();

    public RfcGridChunk Grid => Level.Grid!;

    /// <summary>The room on the ground: x and z from min to max (walls stand on these lines).</summary>
    public static (Vector2 Min, Vector2 Max) Bounds
    {
        get
        {
            var grid = new RfcGridChunk { Width = StoryStart.GridWidth, Height = StoryStart.GridHeight };
            var first = grid.CellCentre(FirstColumn, FirstRow);
            var last = grid.CellCentre(FirstColumn + Columns - 1, FirstRow + Rows - 1);
            float h = RfcGridChunk.CellSize / 2;
            return (new Vector2(first.X - h, first.Y - h), new Vector2(last.X + h, last.Y + h));
        }
    }

    public byte[] Write() => RfcWriter.Write(Level);

    /// <summary>
    /// The room's key among a project's edited levels (<see cref="Projects.EckProject.SaveLevel"/>, file
    /// <c>levels/startroom.rfc</c>). Not a file of the game: the room goes in place of exanima01 only when a playtest
    /// starts in it.
    /// </summary>
    public static readonly AssetPath ProjectSource = new("ECK.rpk", "startroom.rfc");

    /// <summary>A level of the kit's own that goes in place of exanima01: this room or the island (<see cref="StartLevels"/>).</summary>
    public static bool IsProjectSource(AssetPath path) => StartLevels.IsRoom(path) || StartLevels.IsIsland(path);

    /// <summary>Which of them this is.</summary>
    public AssetPath Source { get; init; } = ProjectSource;

    /// <summary>Where the opponent stands (<see cref="OpponentOffset"/> from the player).</summary>
    public static Vector3 OpponentPosition => StoryStart.Player + OpponentOffset;

    /// <summary>
    /// Which way it looks: at the player's place. Yaw like the game's records: radians about the vertical, 0 faces +Z
    /// (atan2(x, z), FUN_100019f00).
    /// </summary>
    public static float OpponentYaw => MathF.Atan2(-OpponentOffset.X, -OpponentOffset.Z);

    private static bool IsCreatures(RfcTopChunk c) => c is RfcRawTopChunk raw && raw.Type == CreaturesChunk;

    /// <summary>
    /// The room as the editor edits it: built with exanima01's creature base and the templates it names (clothes and gear),
    /// so creatures can be put in (0.9.49). <paramref name="opponent"/> — with the opponent, a creature of the room like any
    /// other (0.9.50): moved, dressed, taken away; until then the launch put it in and it could not be touched.
    /// </summary>
    public static byte[] EditableFile(GameData game, LevelObjects.Globals globals, bool opponent = false)
    {
        var room = Build(game, globals, new StartRoomOptions(Opponent: true));
        SetPeople(room.Level, People(room.Level), keepBase: true, alone: !opponent);
        return RfcWriter.Write(room.Level);
    }

    /// <summary>
    /// A room saved by an earlier kit as this one keeps it: the creature base (0.9.49), the torches with textures and the
    /// opponent as a creature of the room (0.9.50; <paramref name="opponent"/> — whether the launch put it in). Such a room is
    /// told by its torches; one of this kit comes back as it is (the same array).
    /// </summary>
    public static byte[] Upgrade(GameData game, LevelObjects.Globals globals, byte[] data, bool opponent = false)
    {
        var based = WithCreatureBase(game, data);
        var good = WithGoodTorches(globals, based);
        return opponent && !ReferenceEquals(good, based) ? WithOpponent(good) : good;
    }

    /// <summary>The opponent's template in a room's creature base, null without one.</summary>
    public static uint? OpponentTemplate(RfcFile level) =>
        LevelCreatures.BaseChunk(level) is { Length: > 8 } chunk ? FindCreatureTemplate(chunk.AsSpan(8), OpponentName) : null;

    /// <summary>The room with the opponent at its place, when it is not in it yet.</summary>
    private static byte[] WithOpponent(byte[] data)
    {
        var level = RfcReader.Parse(data);
        if (People(level) is not { } people || OpponentTemplate(level) is not { } template || people.Creatures.Any(c => c.FromLevelBase && c.Template == template))
            return data;
        people.Creatures.Add(RfcCreature.Plain(template, OpponentPosition, OpponentYaw));
        SetPeople(level, people, keepBase: true);
        return RfcWriter.Write(level);
    }

    /// <summary>
    /// The torches of a room saved before 0.9.50: every object of <see cref="TorchWithoutTextures"/> becomes the game's own
    /// torch in the same place, and the torch by the player — until then laid by the game's code — an object of the room.
    /// </summary>
    public static byte[] WithGoodTorches(LevelObjects.Globals globals, byte[] data)
    {
        var level = RfcReader.Parse(data);
        if (level.ObjectDb is not { } db || LevelObjects.Read(level, globals) is not { } objects)
            return data;
        var old = objects.Where(o => string.Equals(o.Model, TorchWithoutTextures, StringComparison.OrdinalIgnoreCase)).ToList();
        if (old.Count == 0)
            return data;
        foreach (var o in old)
            o.Instance.Ref = StoryStart.TorchTemplate;
        db.Instances.Add(FloorTorch());
        Log.Info("startroom", $"Факелы без текстур ({TorchWithoutTextures}) заменены на {WallTorchModel}: {old.Count}");
        return RfcWriter.Write(level);
    }

    /// <summary>A room saved before 0.9.49 has no creature base: it gets the same one, with nobody in it. The other rooms come back as they are.</summary>
    public static byte[] WithCreatureBase(GameData game, byte[] data)
    {
        var level = RfcReader.Parse(data);
        if (level.Grid == null || level.Chunks.Any(IsCreatures))
            return data;
        var (chunk, _) = OpponentChunk(game.ReadModel(StoryStart.Level), []);
        if (chunk == null)
            return data;
        SetPeople(level, CreatureChunk.Parse(chunk.Chunk.Data), keepBase: true, alone: true);
        return RfcWriter.Write(level);
    }

    private static CreatureChunk? People(RfcFile level) =>
        level.Chunks.OfType<RfcRawTopChunk>().FirstOrDefault(IsCreatures) is { } raw ? CreatureChunk.Parse(raw.Chunk.Data) : null;

    /// <summary>
    /// The room's creature chunk written anew, where <see cref="Build"/> puts it (before the environment block). Nobody in
    /// it — the chunk goes, as the game's checked rooms have it, unless <paramref name="keepBase"/>.
    /// </summary>
    private static void SetPeople(RfcFile level, CreatureChunk? people, bool keepBase, bool alone = false)
    {
        level.Chunks.RemoveAll(IsCreatures);
        if (people == null)
            return;
        if (alone)
            people.Creatures.Clear();
        if (people.Creatures.Count == 0 && !keepBase)
            return;
        int env = level.Chunks.FindIndex(c => c.Type == RfcChunkTypes.Environment);
        level.Chunks.Insert(env >= 0 ? env : level.Chunks.Count, new RfcRawTopChunk(new RfcRawChunk(CreaturesChunk, people.Write())));
    }

    /// <summary>
    /// A room edited in the editor (a file of <see cref="EditableFile"/>, changed) for a playtest: as it is, with the creatures
    /// it has. <paramref name="opponent"/> is asked only by a room of an earlier kit (<see cref="Upgrade"/>).
    /// </summary>
    public static StartRoomLevel FromFile(GameData game, LevelObjects.Globals globals, byte[] data, bool opponent, AssetPath? source = null)
    {
        bool island = source is { } from && StartLevels.IsIsland(from);
        var level = RfcReader.Parse(island ? data : Upgrade(game, globals, data, opponent));
        if (level.Grid == null)
            throw new InvalidDataException("В файле стартовой комнаты нет сетки стен и пола");
        var people = People(level);
        var enemy = OpponentTemplate(level) is { } template && people?.Creatures.FirstOrDefault(c => c.FromLevelBase && c.Template == template) is { } it
            ? new LevelCreature(template, OpponentName, it.Position, it.Yaw) : null;
        SetPeople(level, people, keepBase: false);
        return new StartRoomLevel { Level = level, Objects = LevelObjects.Read(level, globals), Opponent = island ? null : enemy, Source = source ?? ProjectSource };
    }

    /// <summary>
    /// The level as a change of the test copy: it takes the place of exanima01, and exanima01's ".rft" (data of the
    /// original's geometry) is left out of the copy.
    /// </summary>
    public BuiltLevel ToBuiltLevel() =>
        new(StartLevels.IsIsland(Source) ? "Остров" : "Стартовая комната", StoryStart.Level, Write(), Objects.Count) { RemoveEntries = [StoryStart.Terrain.Entry], From = Source };

    public static StartRoomLevel Build(GameData game, LevelObjects.Globals globals, StartRoomOptions? options = null)
    {
        options ??= new StartRoomOptions();
        var original = game.ReadModel(StoryStart.Level);
        var notes = new List<string>();
        var level = new RfcFile { Version = RfcChunkTypes.VersionCurrent };

        // plain walls only: in GEWS_UWA02 wall 1 is a low wall (265 of 626, the void shows above it), 2 a niche with a grate
        level.Chunks.Add(RoomGrid.Place(StoryStart.GridWidth, StoryStart.GridHeight, FirstColumn, FirstRow, Columns, Rows,
            WallSet, FloorSet, options.Seed, wallVariants: 1));

        LevelCreature? opponent = null;
        RfcRawTopChunk? creatures = null;
        byte[]? templates = null, strings = null;
        if (options.Opponent)
        {
            (creatures, opponent) = OpponentChunk(original, notes);
            // the creature base points at templates of the level (bit 31): its clothes and gear; take them along
            if (creatures != null && original.ObjectDb is { } odb)
            {
                templates = odb.Templates;
                strings = odb.Strings;
            }
        }

        var db = new RfcObjectDbChunk();
        // a level without templates of its own has neither of the two chunks (the game's arena3)
        if (templates != null)
        {
            db.SubChunks.Add(new RfcRawChunk(RfcChunkTypes.ObjectTemplates, templates));
            db.SubChunks.Add(new RfcRawChunk(RfcChunkTypes.ObjectStrings, strings ?? LevelTemplates.EmptyStrings()));
        }
        db.SubChunks.Add(new RfcRawChunk(RfcChunkTypes.ObjectInstances, []));

        var placements = new RfcPlacementsChunk();
        foreach (var (holder, torch) in WallTorches())
        {
            placements.Items.Add(new RfcPlacement { Name = Name16.From(HolderName), LocalMatrix = holder });
            db.Instances.Add(new RfcObjectInstance { Ref = StoryStart.TorchTemplate, LocalMatrix = torch });
        }
        db.Instances.Add(FloorTorch());
        foreach (var (template, offset, tilt, yaw) in Loose)
        {
            if (!globals.Database.Contains(template) || string.IsNullOrEmpty(globals.Database.Model(template)))
            {
                notes.Add($"Предмет {template} не найден в базе игры — пропущен");
                continue;
            }
            var turn = Matrix4x4.CreateRotationX(tilt * MathF.PI / 180f) * Matrix4x4.CreateRotationY(yaw * MathF.PI / 180f);
            db.Instances.Add(new RfcObjectInstance
            {
                Ref = template,
                LocalMatrix = turn * Matrix4x4.CreateTranslation(StoryStart.Player + offset),
            });
        }

        level.Chunks.Add(placements);
        level.Chunks.Add(db);
        if (creatures != null)
            level.Chunks.Add(creatures);
        var env = original.Chunks.OfType<RfcRawTopChunk>().FirstOrDefault(c => c.Type == RfcChunkTypes.Environment);
        if (env != null)
            level.Chunks.Add(new RfcRawTopChunk(new RfcRawChunk(env.Type, env.Chunk.Data)));
        else
            notes.Add("У exanima01 нет блока окружения — уровень собран без него");

        var room = new StartRoomLevel { Level = level, Objects = LevelObjects.Read(level, globals), Opponent = opponent };
        room.Notes.AddRange(notes);
        foreach (var n in notes)
            Log.Warn("startroom", n);
        return room;
    }

    /// <summary>
    /// The main menu room's east-wall holder and torch relative to the middle of their cell border (a wall on the +X
    /// side of a cell, facing −X into the room), as stored in menuscene.rfc.
    /// </summary>
    internal static (Matrix4x4 Holder, Matrix4x4 Torch) MenuTorchPair()
    {
        var toWall = Matrix4x4.CreateTranslation(-MenuWall);
        return (RfcMatrix.ToMatrix(MenuHolder) * toWall, RfcMatrix.ToMatrix(MenuTorch) * toWall);
    }

    /// <summary>
    /// Holder (placement) and torch (database object) for the middle of each wall: the main menu room's east-wall
    /// pair, moved from its wall to ours and turned to face into the room.
    /// </summary>
    public static IEnumerable<(Matrix4x4 Holder, Matrix4x4 Torch)> WallTorches()
    {
        var (min, max) = Bounds;
        var mid = (min + max) / 2;
        var (holder, torch) = MenuTorchPair();
        // the menu's wall faces −X into the room (its outside is +X); turn it to each wall of ours
        (float Turn, Vector3 At)[] walls =
        [
            (0f, new Vector3(max.X, 0, mid.Y)),                 // east (+X)
            (MathF.PI / 2, new Vector3(mid.X, 0, min.Y)),      // north (−Z)
            (MathF.PI, new Vector3(min.X, 0, mid.Y)),          // west (−X)
            (-MathF.PI / 2, new Vector3(mid.X, 0, max.Y)),     // south (+Z)
        ];
        foreach (var (turn, at) in walls)
        {
            var place = Matrix4x4.CreateRotationY(turn) * Matrix4x4.CreateTranslation(at);
            yield return (holder * place, torch * place);
        }
    }

    /// <summary>
    /// Chunk 0xCAC00001 with one creature: exanima01's creature base as it is (u32 count; base chunk 0xCECDDB00) and a
    /// record {u32 template | bit 31; f32 x, y, z; f32 yaw; u32 state 0} (docs/RESEARCH.md §4.8).
    /// </summary>
    private static (RfcRawTopChunk? Chunk, LevelCreature? Creature) OpponentChunk(RfcFile original, List<string> notes)
    {
        var raw = original.Chunks.OfType<RfcRawTopChunk>().FirstOrDefault(c => c.Type == CreaturesChunk)?.Chunk.Data;
        if (raw == null || raw.Length < 12)
        {
            notes.Add("У exanima01 нет базы существ — противника не будет");
            return (null, null);
        }
        int at = 4;
        uint type = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(at));
        int size = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(at + 4));
        if (type != CreatureBase || size < 8 || at + 8 + size > raw.Length)
        {
            notes.Add("База существ exanima01 не такая, как ожидалось — противника не будет");
            return (null, null);
        }
        var baseChunk = raw.AsSpan(at, 8 + size).ToArray();
        uint? template = FindCreatureTemplate(raw.AsSpan(at + 8, size), OpponentName);
        if (template == null)
        {
            notes.Add($"В базе существ exanima01 нет «{OpponentName}» — противника не будет");
            return (null, null);
        }
        var position = OpponentPosition;
        float yaw = OpponentYaw;
        var w = new ByteWriter();
        w.U32(1);
        w.Bytes(baseChunk);
        w.U32(CreatureRecord);
        w.U32(24);
        w.U32(template.Value | 0x80000000);
        w.F32(position.X);
        w.F32(position.Y);
        w.F32(position.Z);
        w.F32(yaw);
        w.U32(0);
        var chunk = new RfcRawTopChunk(new RfcRawChunk(CreaturesChunk, w.ToArray()));
        return (chunk, new LevelCreature(template.Value, OpponentName, position, yaw));
    }

    /// <summary>Base of creatures (objdb format, magic 0xDBACCD00): the template whose part 0xCDAC07 is named <paramref name="name"/>.</summary>
    public static uint? FindCreatureTemplate(ReadOnlySpan<byte> body, string name)
    {
        if (body.Length < 8)
            return null;
        int table = BinaryPrimitives.ReadInt32LittleEndian(body[4..]);
        if (table < 16 || table % 16 != 0 || 8 + table > body.Length)
            return null;
        var blob = body[(8 + table)..];
        for (int i = 0; i < table / 16 - 1; i++)
        {
            var e = body.Slice(8 + i * 16, 16);
            uint id = BinaryPrimitives.ReadUInt32LittleEndian(e);
            int off = BinaryPrimitives.ReadInt32LittleEndian(e[8..]);
            int len = BinaryPrimitives.ReadInt32LittleEndian(e[12..]);
            if (len < 24 || off < 0 || off + len > blob.Length)
                continue;
            var rec = blob.Slice(off, len);
            if (BinaryPrimitives.ReadUInt32LittleEndian(rec) != 0xCDAC07)
                continue;
            if (string.Equals(RdbText(rec.Slice(8, 16)), name, StringComparison.OrdinalIgnoreCase))
                return id;
        }
        return null;
    }

    private static string RdbText(ReadOnlySpan<byte> b)
    {
        int n = b.IndexOf((byte)0);
        return System.Text.Encoding.Latin1.GetString(n < 0 ? b : b[..n]);
    }
}
