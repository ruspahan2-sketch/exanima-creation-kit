using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Rules;
using Eck.Core.Talk;
using Eck.Core.Trade;

namespace Eck.Core.Levels.Island;

/// <summary>Who is on the island, what can be found there, where it leads.</summary>
public sealed partial class IslandLevel
{
    /// <summary>The number the trader has among the creatures of the level (<see cref="RuleEdits.NumberOf"/>).</summary>
    public uint TraderNumber { get; private set; }
    /// <summary>What the trader sells and buys; kept in the project beside the level (<see cref="TradeEdits"/>).</summary>
    public Trader Trader { get; } = new()
    {
        Name = "Гас", Goods = Goods.OneHanded | Goods.TwoHanded | Goods.Armour | Goods.Clothes | Goods.Shields | Goods.Supplies, Rank = GoodsRank.Simple, Amount = GoodsAmount.Usual, Asks = 1.5f, Gives = 0.25f,
        Purse = 600, Minutes = 15, Always = [new TraderThing { Item = 18, Count = 3 }, new TraderThing { Item = 31, Count = 4 }],
    };
    /// <summary>The number of the trader's talk in a project (talks/56900.json): far from those the kit gives to new ones, from 40 000 on.</summary>
    public const uint TalkId = 56_900;

    /// <summary>What he says to whoever comes up, and what he can be asked: his goods, the town, the way on, what is worth looking for.</summary>
    public static OwnTalk Words()
    {
        static TalkLine Line(int who, string text, string act = "", params TalkLine[] then) => new() { Texts = [new TalkText(who, text)], Do = act, Then = [.. then] };
        static TalkTopic Asked(string name, float x, float y, string question, string answer) =>
            new() { Name = name, Again = 14, X = x, Y = y, Lines = [Line(2, question, then: Line(1, answer))] };
        return new OwnTalk
        {
            Id = TalkId, Name = "Гас, торговец", Feeling = 50, Greeting = "Встреча",
            Topics =
            [
                new TalkTopic
                {
                    Name = "Встреча", Kind = TalkTopicKind.CreatureStarts, Again = 8, X = 40, Y = 40,
                    Lines = [Line(1, "Живой! С того корабля, что разбило ночью? Подходи, не бойся. Есть монета — найдётся и товар.")],
                },
                new TalkTopic { Name = "Товар", Again = 14, X = 40, Y = 180, Lines = [Line(2, "Покажи товар.", TalkScripts.Actions.First(a => a.Key == "trade").Make("", ""))] },
                Asked("Город", 340, 40, "Что это за город?", "Был богатый, с гаванью. Теперь там одни мертвецы, и стража до сих пор стоит у ворот. За мою ограду они не заходят."),
                Asked("Выход", 340, 180, "Как отсюда выбраться?", "Морем — никак. Остаётся вниз: за северными воротами кладбище, под холмом склеп, из него лестница. Ворота склепа заперты, отпирает их рычаг в часовне."),
                Asked("Усадьба", 340, 320, "Где тут есть чем поживиться?", "В усадьбе у рынка хозяин запирал спальню. Ключ держал капитан стражи, у себя в сундуке. Караульня — первый дом слева за южными воротами."),
            ],
        };
    }

    /// <summary>The player's money at the beginning, coppers.</summary>
    public const int Money = 300;

    /// <summary>The level the crypt's stairs lead to: Exanima02, the gate exanima01 has there.</summary>
    private const uint NextLevel = 3, Gate = 0;

    /// <summary>Where he comes to himself: on the southern beach, his face to the land.</summary>
    public static Vector2 Landing => At(29.9f, 53.75f);

    /// <summary>The man from the wreck: the game's new character with a cudgel in his hand.</summary>
    public static byte[] Castaway() => CharacterRecord.WithHeld(Hero.Plain(), 0, 0x11A);

    private static float YawTo(Vector2 from, Vector2 to) => MathF.Atan2(to.X - from.X, to.Y - from.Y);

    /// <summary>What one stands on at a place: the floor of a house, else the ground.</summary>
    private float FloorAt(Vector2 p)
    {
        var (c, r) = CellOf(p);
        uint walls = _m.Grid.Walls[r * Cells + c];
        return (walls & LevelTerrain.TerrainCell) == 0 ? 0 : Height(p);
    }

    private RfcCreature Someone(string level, uint template, float c, float r, float facing, string? name = null, Func<byte[], byte[]>? change = null)
    {
        var p = At(c, r);
        return _m.AddCreature(_m.Source(level), template, new Vector3(p.X, FloorAt(p) + 2, p.Y), facing * MathF.PI / 180, name, change);
    }

    /// <summary>A place of a piece of the game's level, here.</summary>
    private static Vector3 In(PlacedPiece piece, float c, float r, float y = 0) =>
        piece.At(new Vector3((c - piece.Source.Grid.Width / 2) * Cell, y, (r - piece.Source.Grid.Height / 2) * Cell));

    private static (float C, float R) CellsOf(Vector3 p) => (p.X / Cell + Cells / 2, p.Z / Cell + Cells / 2);

    private void Settlers()
    {
        var beach = Landing;
        Start = new StandPlace(new Vector3(beach.X, Height(beach), beach.Y), MathF.PI);
        Place("берег", 29.9f, 53.75f);
        Place("дом торговца", 27.5f, 45.3f);
        Place("южные ворота", 32, 39.3f);
        Place("рынок", 32, 28.6f);
        Place("северные ворота", 32, 15.4f);
        Place("часовня", 31.5f, 14.3f);
        Place("кладбище", 24.4f, 9.4f);
        Place("склеп", 18.4f, 7.5f);
        Place("гавань", 47.6f, 27);
        Place("ферма", 44.4f, 46.4f);
        Place("посёлок", 17.4f, 45.4f);
        Place("лагерь в лесу", 13.2f, 26.4f);
        Place("пруд", 15.6f, 37.4f);
        Place("развалины", 47.4f, 12.6f);

        Seller();
        Dead();
        WayOn();
        Locks();
        Gifts();
    }

    private void Place(string name, float c, float r)
    {
        var p = At(c, r);
        Places.Add(new IslandPlace(name, new Vector3(p.X, FloorAt(p), p.Y)));
    }

    /// <summary>The one living man: behind his counter, the way to it free.</summary>
    private void Seller()
    {
        var house = Piece(TraderHouse);
        // (whoever trades hands things over: no more than four and a half metres from the other side of the counter, eck_trade.c)
        var at = In(house, 15.55f, 15.7f);
        var towards = In(house, 15.55f, 16.25f);
        var roles = CharacterRoles.Parse(TalkEdits.Apply(_game.Read(TalkEdits.Target), [Words()], ties: true));
        var man = _m.AddCreature(_m.Source("exanima08"), 23, at with { Y = 2 }, YawTo(new(at.X, at.Z), new(towards.X, towards.Z)), "Trader", r =>
        {
            var ready = TradeEdits.Ready(roles, r);
            return CharacterRecord.Roles(ready) is { } list ? CharacterRecord.WithRoles(ready, TalkEdits.With(roles, list, TalkId)) : ready;
        });
        TraderNumber = RuleEdits.NumberOf(man);
        // a lamp over the counter
        _m.Lights.Add(LevelLight.NewNode(at with { Y = 235 }, new Vector3(1, 0.8f, 0.55f), 1.5f, 700));
        var (c, r2) = CellsOf(towards);
        Places.Add(new IslandPlace("прилавок", towards with { Y = 0 }));
        _ = (c, r2);
    }

    /// <summary>The dead: the watch at the gates, those who hold the market, some in the houses, the strong ones at the graves and below. None near the beach and the trader.</summary>
    private void Dead()
    {
        const string rich = "exanima08", grave = "exanima67_c1";
        // the watch of the town still stands at its gates
        Someone(rich, 24, 31.7f, 36.9f, 0, "Gate Guard 1");
        Someone(rich, 25, 32.7f, 37.4f, 0, "Gate Guard 2");
        Someone(rich, 26, 31.4f, 17.2f, 180, "North Guard 1");
        Someone(rich, 46, 32.6f, 17.4f, 180, "North Guard 2");
        Someone(rich, 40, 22.6f, 26.8f, 270, "West Guard");
        Someone(rich, 57, 42.4f, 26.9f, 90, "East Guard");
        // three go about the market
        Someone(rich, 14, 30.5f, 28.3f, 90, "Market 1");
        Someone(rich, 15, 33.7f, 26.2f, 200, "Market 2");
        Someone(rich, 41, 32.6f, 29.6f, 330, "Market 3");
        // in the houses
        void House(string name, params (uint T, float C, float R, float Turn, string Level)[] who)
        {
            var piece = Piece(name);
            int n = 0;
            foreach (var (t, c, r, turn, level) in who)
            {
                var at = In(piece, c, r);
                var p = new Vector2(at.X, at.Z);
                _m.AddCreature(_m.Source(level), t, new Vector3(at.X, FloorAt(p) + 2, at.Z), turn * MathF.PI / 180 + piece.Turn * MathF.PI / 2, $"House {piece.Id}-{++n}");
            }
        }
        House("Дом богача", (30, 19.4f, 25.6f, 90, rich), (54, 18.6f, 28.5f, 200, rich));
        House("Усадьба", (32, 12.4f, 14.5f, 180, rich), (22, 10.6f, 13.4f, 90, rich), (56, 8.45f, 10.5f, 0, rich));
        House("Кузница", (58, 26.4f, 19.4f, 200, rich));
        House("Таверна", (33, 15.5f, 37.5f, 30, rich), (34, 14.6f, 35.2f, 180, rich));
        House("Стеклодувня", (31, 16.6f, 28.4f, 90, rich));
        House("Дом суконщика", (52, 42.4f, 27.6f, 0, rich));
        House("Караульня", (11, 17.4f, 18.6f, 180, rich), (45, 16.5f, 19.5f, 0, rich));
        House("Склад гавани", (51, 28.6f, 23.4f, 90, rich));
        House("Часовня", (30, 20.4f, 17.6f, 180, rich), (54, 22.6f, 17.4f, 180, rich));
        // the harbour
        Someone(rich, 41, 48.2f, 26.2f, 270, "Harbour 1");
        Someone(rich, 14, 47.2f, 28.8f, 300, "Harbour 2");
        // the graveyard and the way to the crypt
        Someone(grave, 4, 21.6f, 10.4f, 90, "Grave 1");
        Someone(grave, 5, 23.4f, 13.2f, 0, "Grave 2");
        Someone(grave, 6, 19.8f, 12.6f, 45, "Grave 3");
        Someone(grave, 7, 20, 7.9f, 90, "Crypt Guard");
        // below: the game's own guards of the place, where they stand there
        foreach (var w in _m.Source(grave).Creatures.Where((_, i) => i % 2 == 0 || i < 4).ToList())
        {
            var at = Piece(Crypt).At(w.Position);
            _m.AddCreature(_m.Source(grave), w.Template, at, w.Yaw + Piece(Crypt).Turn * MathF.PI / 2);
        }
        // the farm: with the tools they had; the hamlet, the forest, the ruins with their lord
        Someone(rich, 12, 43.6f, 45.6f, 200, "Farm 1");
        Someone(rich, 13, 46, 48.4f, 100, "Farm 2");
        Someone(rich, 44, 47.8f, 45.4f, 260, "Farm 3");
        Someone(rich, 31, 15.2f, 45, 90, "Hamlet 1");
        Someone(rich, 33, 17.9f, 43.8f, 200, "Hamlet 2");
        Someone(rich, 32, 11.2f, 22.6f, 160, "Forest 1");
        Someone(rich, 16, 47.4f, 10.2f, 0, "Hill Lord");
        Someone(rich, 55, 46, 11.9f, 30, "Hill 1");
    }

    /// <summary>The stairs at the far end of the crypt go down into the story, and whoever comes back comes up them.</summary>
    private void WayOn()
    {
        var crypt = Piece(Crypt);
        var from = crypt.Source;
        foreach (var i in from.File.ObjectDb!.Instances.Where(i => i.UsesLevelTemplate && from.Templates!.Part(i.TemplateId, RdbPart.Trigger) != null))
        {
            string name = from.Templates!.Name(i.TemplateId) ?? "";
            bool exit = name.Equals(">exanima67_1", StringComparison.OrdinalIgnoreCase), arrival = name.Equals("exanima67_1", StringComparison.OrdinalIgnoreCase);
            if (!exit && !arrival || LevelTrigger.Parse(from.Templates.Part(i.TemplateId, RdbPart.Trigger)!) is not { } was)
                continue;
            var trigger = was with { Flags = exit ? 0x1120u : 0x1040u, A = Gate, B = NextLevel, Script = "" };
            uint reference = _m.AddTemplate(TriggerTemplates.IndexKind, TriggerTemplates.Record(exit ? ">exanima02" : "Exanima02", trigger));
            _m.Things.Add(new RfcObjectInstance { Ref = reference, LocalMatrix = i.LocalMatrix * crypt.World });
            Places.Add(new IslandPlace(exit ? "выход из склепа" : "лестница склепа", crypt.At(i.Position) with { Y = FloorAt(new(crypt.At(i.Position).X, crypt.At(i.Position).Z)) }));
        }
    }

    /// <summary>A place by a wall of a house where nothing stands and no door opens, and where it looks from there; null — there is none.</summary>
    private (Vector2 At, float Yaw)? ByWall(PlacedPiece piece, float fromMiddle, float radius)
    {
        MarkWhatStands();
        foreach (var (c, r) in piece.Cells.Values.OrderBy(k => Hash(k.Column, k.Row, 503)))
            for (int side = 0; side < 4; side++)
            {
                if ((_m.Grid.Walls[r * Cells + c] >> (4 * side) & 0xF) != 7)
                    continue;
                var towards = TestFacilityLevel.Outward(side);
                var at = At(c + 0.5f, r + 0.5f) + new Vector2(towards.X, towards.Z) * fromMiddle;
                if (!Stands(at, radius) && !Stands(at - new Vector2(towards.X, towards.Z) * 90) && !NearDoor(at, 170))
                    return (at, MathF.Atan2(-towards.X, -towards.Z));
            }
        return null;
    }

    /// <summary>The bedroom of the manor is locked; its key lies in the captain's chest in the guard house (the trader tells of it).</summary>
    private void LockedRoom()
    {
        var story = _m.Source("exanima01");
        uint key = _m.Take(story, RfcObjectInstance.LevelTemplateBit | TestFacilityLevel.KeyTemplate), chest = _m.Take(story, RfcObjectInstance.LevelTemplateBit | TestFacilityLevel.ChestTemplate);
        var stood = story.File.ObjectDb!.Instances.FirstOrDefault(i => i.UsesLevelTemplate && i.TemplateId == TestFacilityLevel.ChestTemplate);
        var place = ByWall(Piece("Караульня"), 161, 62);
        var things = _m.Globals.Database;
        if (key == 0 || chest == 0 || stood == null || place is not { } free || _m.DoorAt(37, 18, 2) is not { UsesLevelTemplate: false } door ||
            things.Record(door.TemplateId) is not { } leaf || TemplateRecord.Part(leaf, RdbPart.Door) is not { } part || TemplateRecord.Part(_m.TemplateOf(chest), RdbPart.Container) is not { } box)
        {
            Notes.Add("спальня усадьбы не заперта: нет двери, ключа или места для сундука");
            return;
        }
        Shut(door, door.TemplateId);
        // (a door of the game's base is as it is everywhere: this one has a template of its own that names the key)
        door.Ref = _m.AddTemplate(things.KindOf(door.TemplateId), TemplateRecord.WithPart(leaf, RdbPart.Door, DoorPart.WithKey(part, key)));
        door.Variant |= TestFacilityLevel.GateLocked;
        var inside = ContainerPart.Entries(box);
        inside.Add(ContainerPart.NewEntry(box, key, inside.Count));
        _m.ReplaceTemplate(chest, TemplateRecord.WithPart(_m.TemplateOf(chest), RdbPart.Container, ContainerPart.WithEntries(box, inside)));
        var stands = LevelDocument.CopyInstance(stood, Matrix4x4.CreateRotationY(free.Yaw) * Matrix4x4.CreateTranslation(free.At.X, stood.Position.Y, free.At.Y));
        stands.Ref = chest;
        _m.Things.Add(stands);
        Places.Add(new IslandPlace("сундук капитана", new Vector3(free.At.X + MathF.Sin(free.Yaw) * 90, 0, free.At.Y + MathF.Cos(free.Yaw) * 90)));
        Places.Add(new IslandPlace("спальня усадьбы", new Vector3(door.Position.X, 0, door.Position.Z)));
    }

    /// <summary>A door that is to keep somebody out stands shut: in the models the leaves are half open, and a lock holds a shut leaf only [SEEN].</summary>
    private void Shut(RfcObjectInstance door, uint global)
    {
        if (_m.Globals.Database.Model(global) is not { Length: > 0 } model || _game.FindEntry(_game.ItemModelPath(model)) == null)
            return;
        var poses = DoorLeaf.Pose(_game.ReadModel(_game.ItemModelPath(model)), door.LocalMatrix, door.SubChunks, _ => 0);
        door.SubChunks.Clear();
        door.SubChunks.AddRange(poses);
    }

    /// <summary>«UB6 Gate Brass A» of the game's base: two leaves of bars for a wide doorway.</summary>
    private const uint BrassGate = 0x2A2;

    /// <summary>
    /// The gate of the crypt with its lever in the chapel. (A gate on hinges, not a portcullis: the game moves nothing that is far from the player. The signal of the lever unlocks either, but the motor that
    /// runs a portcullis aside pulls for some seconds only, and eighty metres away it pulls at a body that sleeps [SEEN]; leaves on hinges he pushes open himself.)
    /// </summary>
    private void Locks()
    {
        LockedRoom();
        var story = _m.Source("exanima01");
        // a lever of exanima01 (docs/ENTITY_SYSTEM.md) and the gate: they name each other
        uint lever = _m.Take(story, 0x80000000 | TestFacilityLevel.LeverTemplate), gate = _m.Globals.Database.Record(BrassGate) is { } bars ? _m.AddTemplate(_m.Globals.Database.KindOf(BrassGate), bars) : 0;
        if (gate == 0 || lever == 0)
        {
            Notes.Add("в игре нет ворот или рычага: склеп открыт");
            return;
        }
        var record = _m.TemplateOf(gate);
        if (TemplateRecord.Part(record, RdbPart.Door) is { } door)
            _m.ReplaceTemplate(gate, TemplateRecord.WithPart(record, RdbPart.Door, DoorPart.WithKey(DoorPart.Driven(door, slides: false), lever)));
        record = _m.TemplateOf(lever);
        if (TemplateRecord.Part(record, RdbPart.Operative) is { } handle)
            _m.ReplaceTemplate(lever, TemplateRecord.WithPart(record, RdbPart.Operative, OperativeFields.WithTarget(handle, LinkField.A, gate)));
        var way = Piece(Crypt).Doorways.First();
        var leaves = _m.HangDoor(gate, way.Column, way.Row, way.Side);
        leaves.Variant |= TestFacilityLevel.GateLocked;
        Shut(leaves, BrassGate);
        // the lever in the chapel, where whoever comes in sees it: on the front of the stage under the statue, between the fires; the grate is down now. (It is one for a wall: its back is where it stands.)
        var at = At(31.5f, 11.3f);
        const string stage = "stagestatue_fr_b";
        if (_m.Furniture.FirstOrDefault(p => p.Name.Text.Equals(stage, StringComparison.OrdinalIgnoreCase)) is { } front)
            at.Y = WalkMap.PointsOf(_game.ReadModel(new AssetPath("Objlib.rpk", stage))).Select(q => Vector3.Transform(q, front.LocalMatrix)).Where(q => MathF.Abs(q.X - at.X) < 40 && q.Y is > 40 and < 95).Select(q => q.Z).DefaultIfEmpty(at.Y).Max();
        var stands = new RfcObjectInstance { Ref = lever, LocalMatrix = Matrix4x4.CreateTranslation(at.X, 82, at.Y + 1) };
        var first = story.File.ObjectDb!.Instances.FirstOrDefault(i => i.UsesLevelTemplate && i.TemplateId == TestFacilityLevel.LeverTemplate);
        if (story.Templates!.Model(TestFacilityLevel.LeverTemplate) is { Length: > 0 } model && first != null && _game.FindEntry(_game.ItemModelPath(model)) != null)
            stands.SubChunks.AddRange(LeverHandle.Pose(_game.ReadModel(_game.ItemModelPath(model)), stands.LocalMatrix, first.SubChunks, up: true));
        _m.Things.Add(stands);
        Places.Add(new IslandPlace("рычаг", new Vector3(at.X, 0, at.Y + 130)));
    }

    /// <summary>What a man from the sea needs first.</summary>
    private void Gifts()
    {
        void Item(uint id, float c, float r, float turn, float up = 6, Matrix4x4? lean = null) => _m.Lay(id, At(c, r).X, At(c, r).Y, turn * MathF.PI / 180, up, lean ?? Matrix4x4.CreateRotationX(MathF.PI / 2));
        // at the wreck: a hatchet of the crew, a salve, a coat, a torch by the fire
        Item(0x17, 29.4f, 53.3f, 30);
        Item(0x1F, 30.45f, 53, -40);
        Item(0x12, 28.8f, 53.9f, 0, 4, Matrix4x4.Identity);
        Item(0x95, 30.2f, 53.35f, 20, 4, Matrix4x4.Identity);
        // the camp of those who came before: a buckler and a short spear by the tent; the woodcutters' axe
        Item(0x50, 13.5f, 24.9f, 10, 6);
        Item(0x1A6, 12, 25.3f, 70, 6);
        Item(0x3E9, 14.4f, 34.4f, 15, 8);
        // a sword nobody took off the altar of the ruins
        Item(0xC, 47.4f, 11.05f, 60, 10);
    }
}
