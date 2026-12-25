using System.Numerics;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rdb;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Core.Models;
using Eck.Editor.Render;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>
/// The «Библиотека» tab (0.9.50): everything that can be put into the scene as pictures by sections — the game's items, the
/// level's creatures, every race, lights, simple shapes, furniture, doors, chests, mechanisms, triggers and the project's own.
/// Dragging a tile into the 3D view is in MainWindow.PaletteDrag.cs.
/// </summary>
public sealed partial class MainWindow
{
    public const string ItemsSection = "Предметы", CreaturesSection = "Существа", RacesSection = "Расы", LightSection = "Свет", ShapesSection = "Формы",
        FurnitureSection = "Обстановка", DoorsSection = "Двери", ChestsSection = "Хранилища", MechanismsSection = "Механизмы", TriggersSection = "Триггеры", OwnSection = "Своё";

    private Palette _palette = null!;
    private ModelStage? _stage;
    private List<PaletteTile>? _itemTiles, _furnitureTiles, _raceTiles, _lightTiles;
    private readonly Dictionary<LevelObjectKind, List<PaletteTile>> _objectTiles = new();
    private Dictionary<string, uint>? _garmentOf;

    /// <summary>The library of things (the self-test drives it).</summary>
    public Palette Palette => _palette;
    /// <summary>The stage at the top of the right panel.</summary>
    public ModelStage? Stage => _stage;
    /// <summary>The rows of the game's items as the library shows them now.</summary>
    public IReadOnlyList<ItemRow> ItemRows => _palette.Tiles.Select(t => t.Tag).OfType<ItemRow>().ToList();

    private Palette MakePalette()
    {
        var p = new Palette(
        [
            new(ItemsSection, "Оружие, броня, одежда, щиты и все вещи игры", ItemTiles, ["Оружие", "Броня и одежда", "Щиты", "Прочее", "Изменённые", "Свои"], "Предметов нет."),
            new(CreaturesSection, "Готовые существа этого уровня: облик, вещи, роли и поведение — как в игре", CreatureTiles, [],
                "Готовых существ у этого уровня нет: откройте стартовую комнату или уровень игры."),
            new(RacesSection, "Все расы игры: человек, скелет, огр, големы… Сразу нужной расы, без болванок", RaceTiles, [], "Таблица рас не прочитана."),
            new(LightSection, "Свет сцены и то, что горит в игре: факелы, жаровни, лампы", LightTiles, [], "Света нет."),
            new(ShapesSection, "Простые формы: коробка, лестница, пандус, стена с проёмом, колонна — размеры и материал потом справа", ShapeTiles, [], "Форм нет."),
            new(FurnitureSection, "Обстановка уровней: мебель, бочки, лестницы, камни, решётки (Objlib)", FurnitureTiles, FurnitureGroups.Select(g => g.Title).ToList(), "Обстановки нет."),
            new(DoorsSection, "Двери, решётки и ворота: встают в ближайший проём", () => ObjectTiles(LevelObjectKind.Door), [], "Дверей нет."),
            new(ChestsSection, "Сундуки, шкафы, бочки с вещами", () => ObjectTiles(LevelObjectKind.Container), [], "Хранилищ нет."),
            new(MechanismsSection, "Рычаги, плиты, лампы и прочие механизмы", () => ObjectTiles(LevelObjectKind.Mechanism), [], "Механизмов нет."),
            new(TriggersSection, "Невидимые зоны: контрольная точка, выход, скрипт, тревога", TriggerTiles, [], "Триггеров нет."),
            new(OwnSection, "Ваши модели, формы и предметы этого проекта", OwnTiles, [], "Здесь появятся ваши модели (Объекты → Своя модель из файла…), формы и предметы."),
        ]);
        p.Chosen += t =>
        {
            _rightShows = RightSide.Library;
            UpdateRightPanel();
            ShowTile(t);
        };
        p.Activated += t => PutTile(t, null);
        p.Dragging += DragTile;
        p.Dropped += DropTile;
        p.DragCancelled += EndDrag;
        return p;
    }

    /// <summary>Puts a tile's thing into the open level; the answer — why not, null — it is put.</summary>
    public string? PutTile(PaletteTile tile, Vector3? at, Vector3? wall = null)
    {
        _view.EndTool(false);
        var why = at is { } p && wall is { } w
            ? tile.OnWall != null ? tile.OnWall(p, w) : tile.Put(FloorBy(p, w, BeforeWall))
            : tile.Put(at);
        if (why != null)
            _status.Text = why;
        return why;
    }

    // ---------------------------------------------------------------- the sections

    /// <summary>A picture asked of the thumbnails for a thing that is no file by itself; the answer takes the request back.</summary>
    private Func<Action<Bitmap?>, Action> Pictured(string key, Func<ModelLibrary, Task<StageScene?>> scene, bool keep) => done =>
    {
        _thumbs.RequestScene(key, scene, done, keep);
        return () => _thumbs.CancelScene(key, done);
    };

    private PaletteTile ItemTile(uint id, uint kind, string title, string note, IReadOnlyList<string> groups, string badge, object? tag, string words,
        RdbDatabase db, string section = "item", string? caption = null)
    {
        var game = _game!;
        var model = db.Model(id) ?? "";
        // (a garment without a model for the floor is shown as it is worn)
        var (key, scene) = ItemScene(game, id, db);
        var what = LevelObjects.Classify(kind, model, false);
        bool lies = what is LevelObjectKind.Item or LevelObjectKind.Weapon or LevelObjectKind.Apparel or LevelObjectKind.Shield;
        return new PaletteTile
        {
            Key = $"{section}|{id}", Title = title, Caption = caption, Note = note, Groups = groups, Badge = badge, Tag = tag, Words = words,
            Scene = scene, Picture = scene != null ? Pictured(key, scene, keep: id < ItemEdits.FirstOwn) : null,
            Turn = lies ? s => LongAndUpright(s.Min, s.Max) ? Matrix4x4.CreateRotationX(MathF.PI / 2) : Matrix4x4.Identity : null,
            Put = at => AddItemToLevel(id, at),
            // a door jumps into its doorway, a plate into its tile; a lever or a cupboard has its back to the wall
            OnWall = lies || what == LevelObjectKind.Door || FloorPlates.Fits(model) ? null : (at, wall) => AddItemToLevel(id, at, wall),
            Snap = what == LevelObjectKind.Door ? at => FreeDoorway(DoorModel(new AssetPath(LevelObjects.Library, model)), at, DoorwayNear)?.Door
                : FloorPlates.Fits(model) ? at => PlateCell(model, at) is { } cell ? FloorPlates.Place(_doc!.Grid!, cell) : null : null,
        };
    }

    private IReadOnlyList<PaletteTile>? ItemTiles()
    {
        EnsureItems();
        if (_itemEntries == null || _itemGlobals is not { } globals || _game == null)
            return null;
        if (_itemTiles != null)
            return _itemTiles;
        var edits = CurrentItemEdits();
        var db = globals.Database;
        PaletteTile Tile(ItemEntry e)
        {
            bool own = edits?.OwnOf(e.Id) != null || e.Id >= ItemEdits.FirstOwn, changed = !own && edits?.Has(e.Id) == true;
            var groups = new List<string> { e.Kind switch { "оружие" => "Оружие", "одежда" => "Броня и одежда", "щит" => "Щиты", _ => "Прочее" } };
            if (changed)
                groups.Add("Изменённые");
            if (own)
                groups.Add("Свои");
            var row = new ItemRow(e, edits?.Has(e.Id) == true, edits?.TitleOf(e.Id));
            // «Шлем / Barbute A»: 48 things of the game are called «Helmet» (0.9.54)
            var word = row.Own == null ? ItemWords.Of(e.Title, e.Template, e.Model) : null;
            return ItemTile(e.Id, db.KindOf(e.Id), row.Own ?? e.Title, $"{(word != null ? word + " · " : "")}{e.Kind} · G{e.Id}", groups, own ? "★ " : changed ? "● " : "", row,
                $"{e.Title} {e.Template} {e.Model} {word}", db, caption: word != null ? $"{word}\n{e.Template}" : null);
        }
        // the project's own first, then by kind and name; records whose model the game does not have — last
        static int KindOrder(string kind) => kind switch { "оружие" => 0, "щит" => 1, "одежда" => 2, _ => 3 };
        return _itemTiles = _itemEntries.OrderBy(e => edits?.OwnOf(e.Id) == null).ThenBy(e => !HasModel(_game, e.Model)).ThenBy(e => KindOrder(e.Kind))
            .ThenBy(e => edits?.TitleOf(e.Id) ?? e.Title, StringComparer.CurrentCultureIgnoreCase).ThenBy(e => e.Id).Select(Tile).ToList();
    }

    /// <summary>
    /// The game can show an item: its model is put together of pieces (@…) or lies in the packages. Some thirty records of
    /// 0.9.5.2g name a model that the game does not have (ogre armour, «FREE SLOT»…): in the game they are not seen.
    /// </summary>
    private static bool HasModel(GameData game, string? model) =>
        model is { Length: > 0 } && (model.StartsWith('@') || game.FindEntry(game.ItemModelPath(model)) != null);

    private IReadOnlyList<PaletteTile>? ObjectTiles(LevelObjectKind kind)
    {
        EnsureItems();
        if (_itemGlobals is not { } globals || _game == null)
            return null;
        if (_objectTiles.TryGetValue(kind, out var ready))
            return ready;
        var db = globals.Database;
        // (a mechanism says what it is: a lever, a plate — the search finds it by that word too)
        string What(uint id) => kind == LevelObjectKind.Mechanism ? LevelObjects.MechanismText(db.Part(id, RdbPart.Operative)) ?? LevelObjects.CategoryText(kind) : LevelObjects.CategoryText(kind);
        (string Word, int Order) Named(LevelObjects.ItemTemplate t) => kind switch
        {
            LevelObjectKind.Mechanism => TileNames.Mechanism(What(t.Ref), t.Name, t.Title),
            LevelObjectKind.Door => (TileNames.Door(t.Name), 0),
            _ => (TileNames.Chest(t.Title), 0),
        };
        return _objectTiles[kind] = LevelObjects.GlobalTemplates(globals, kind).OrderBy(t => !HasModel(_game, db.Model(t.Ref))).ThenBy(t => Named(t).Order)
            .Select(t => ItemTile(t.Ref, db.KindOf(t.Ref), t.Title ?? t.Name, $"{What(t.Ref)} · G{t.Ref}", [], "", null, $"{t.Name} {db.Model(t.Ref)} {What(t.Ref)} {Named(t).Word}", db, "object",
                $"{Named(t).Word}\n{t.Name}"))
            .ToList();
    }

    /// <summary>The level's creature base, one tile for a template that can be put (<see cref="CreatureTemplates"/>).</summary>
    private IReadOnlyList<PaletteTile> CreatureTiles()
    {
        _creaturesOf = (_doc, 0);
        if (_doc is not { } doc)
            return [];
        // as the project's character is dressed
        var mine = doc.Hero?.Record ?? Hero.Plain();
        var (myLook, myThings) = (CharacterLook.Read(mine), CharacterRecord.Worn(mine));
        uint[] myHands = [CharacterRecord.Hand(mine, 0), CharacterRecord.Hand(mine, 1)];
        Task<StageScene?> Me(ModelLibrary library) => StageScene.Body(library, _ => myLook, g => Outfit.Of(g, myThings, null), g => Outfit.InHands(g, myHands, null));
        var me = new PaletteTile
        {
            Key = "start", Title = "Вы", Note = "ваш персонаж: отсюда начнётся игра", Words = "персонаж игрок начало старт", Scene = Me,
            Picture = Pictured($"start|{Convert.ToHexString(SHA1.HashData(mine))}", Me, keep: true), Turn = _ => Matrix4x4.CreateRotationY(StartRoom.YawFacing(_view.Camera.Forward)),
            Tip = "Место, с которого игра начнётся по F5; персонаж встаёт спиной к камере. В сцене он один — плитка его переставляет", Put = at => PlaceCharacter(at),
        };
        if (!doc.CreaturesEditable)
            return [me];
        var people = doc.CreatureBase;
        _creaturesOf = (doc, people?.Entries.Count ?? 0);
        var templates = doc.File.ObjectDb?.Templates;
        return CreatureTemplates().Select(t =>
        {
            uint id = t.Id | 0x80000000;
            var record = people?.Record(t.Id) ?? [];
            var (look, worn, hands) = (LevelView.LookOf(people, id), LevelView.WornBy(people, id), LevelView.HandsOf(people, id));
            Task<StageScene?> Scene(ModelLibrary library) =>
                StageScene.Body(library, _ => look, g => Outfit.Of(g, worn, templates), g => Outfit.InHands(g, hands, templates));
            string key = $"creature|{doc.Source}|{Convert.ToHexString(SHA1.HashData(record))}|{templates?.Length}";
            return new PaletteTile
            {
                Key = $"creature|{t.Id}", Title = t.Name, Note = CreatureSummary(t.Id), Scene = Scene, Picture = Pictured(key, Scene, keep: true),
                Turn = _ => FaceCamera(), Tip = "Существо уровня: облик, вещи, роли и поведение — его",
                Put = at => AddCreature(t.Id, t.Name, at) == null ? _status.Text ?? "" : null,
            };
        }).Prepend(TraderTile()).Prepend(me).ToList();
    }

    /// <summary>Whose creatures the library shows: the document and how many records its base had.</summary>
    private (LevelDocument? Doc, int Count) _creaturesOf;

    /// <summary>Which way a creature put now looks: at the camera.</summary>
    private Matrix4x4 FaceCamera()
    {
        var f = -_view.Camera.Forward;
        return Matrix4x4.CreateRotationY(MathF.Atan2(f.X, f.Z));
    }

    private IReadOnlyList<PaletteTile> RaceTiles()
    {
        if (_game is not { } game)
            return [];
        if (_raceTiles != null)
            return _raceTiles;
        List<RaceNumbers> races;
        try
        {
            races = RaceStats.Read(game.Read(RaceStats.Target)).OrderBy(r => r.Id).ToList();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or KeyNotFoundException)
        {
            Log.Warn("races", "Таблица рас: " + ex.Message);
            return [];
        }
        return _raceTiles = races.Select(r =>
        {
            Task<StageScene?> Scene(ModelLibrary library) =>
                StageScene.Body(library, _ => CharacterLook.Plain with { RaceId = r.Id }, r.Id == RaceStats.Human ? Outfit.Start : null);
            return new PaletteTile
            {
                // (the tile has room for one name: the game's own word is in the tip, the search finds both)
                Key = $"race|{r.Id}", Title = r.Title.Split(" (")[0], Words = r.Title, Note = $"{r.Title} · шаг {r["walk"]:0.#}, бег {r["run"]:0.#} м/с · здоровье ×{r["health"]:0.##} · сила ×{r["strength"]:0.##}", Tag = r.Id,
                Scene = Scene, Picture = Pictured($"race|{r.Id}", Scene, keep: true), Turn = _ => FaceCamera(),
                Tip = "Новое существо этой расы, без вещей: нападает на игрока. Одеть, вооружить, сменить роль — справа, когда оно выбрано",
                Put = at => AddRace(r.Id, r.Title, at),
            };
        }).ToList();
    }

    /// <summary>
    /// A new creature of a race (0.9.50): the level's own template of that race when it has one (its role and behaviour come
    /// along), else a fighter of the level given another body; without things of its own. One edit. Returns why not.
    /// </summary>
    public string? AddRace(int race, string title, Vector3? at = null)
    {
        if (_doc is not { CreaturesEditable: true } doc)
            return NotEditableText(null);
        var templates = CreatureTemplates();
        CharacterLook? LookOf(uint id) => doc.CreatureBase?.Record(id) is { } r && CharacterRecord.IsValid(r) ? CharacterLook.Read(r) : null;
        var same = templates.FirstOrDefault(t => LookOf(t.Id)?.RaceId == race);
        var fighter = templates.FirstOrDefault(t => t.Name.StartsWith("opponent", StringComparison.OrdinalIgnoreCase));
        if (fighter.Id == 0)
            fighter = templates.FirstOrDefault(t => LookOf(t.Id)?.RaceId == RaceStats.Human);
        var source = race != RaceStats.Human && same.Id > 0 ? same : fighter.Id > 0 ? fighter : templates.FirstOrDefault();
        if (source.Id == 0 || doc.CreatureBase?.Record(source.Id) is not { } from)
            return "В базе существ уровня нет ни одной записи, из которой можно сделать новое существо.";
        // bare: the body, its role and behaviour; a golem gets the crystal it lives by
        var record = CharacterRecord.WithHeld(CharacterRecord.WithHeld(CharacterRecord.WithWorn(from, []), 0, 0, SourceOfTemplate), 1, 0, SourceOfTemplate);
        record = GolemPower.WithCrystal(GolemPower.WithRace(record, race));
        var place = at ?? DropPoint();
        var toCamera = _view.Camera.Eye - place;
        float yaw = MathF.Atan2(toCamera.X, toCamera.Z);
        _view.EndTool(false);
        RfcCreature? made = null;
        ManyEdits(doc, $"Добавить «{title}»", () =>
        {
            made = doc.AddCreature(source.Id, place, yaw, title);
            doc.SetCharacter(made, CharacterRecord.WithName(record, RaceName(title)), $"Раса «{title}»");
        });
        if (made == null)
            return "Существо не добавлено.";
        LoseTrade(made);
        SelectRecord(made);
        _status.Text = $"Добавлено: {title}. Вещи, облик и роль — справа; G — двигать, R — повернуть, Ctrl + Z — отменить.";
        return null;
    }

    /// <summary>The creature's name in the game's 16 bytes: the race's English word («Голем-страж (Golem Guard)» → «Golem Guard»).</summary>
    private static string RaceName(string title)
    {
        int a = title.IndexOf('('), b = title.IndexOf(')');
        return a >= 0 && b > a ? title[(a + 1)..b] : title;
    }

    // -------------------------------------------------- light

    private static readonly (string Title, string Hint, Vector3 Srgb, float Intensity, float Range)[] LightKinds =
    [
        ("Свет комнаты", "Тёплый, как в комнатах игры", LevelLight.DefaultSrgb, LevelLight.DefaultIntensity, LevelLight.DefaultRange),
        ("Свет огня", "Оранжевый, как у факела", new Vector3(1f, 0.62f, 0.32f), 2.2f, 900f),
        ("Холодный свет", "Голубоватый, как из окна или у воды", new Vector3(0.62f, 0.78f, 1f), 1.5f, 1200f),
        ("Белый свет", "Ровный белый", Vector3.One, 1.5f, 1200f),
        ("Красный свет", "Тревога, лава", new Vector3(1f, 0.22f, 0.12f), 2f, 900f),
        ("Зелёный свет", "Яд, колдовство", new Vector3(0.35f, 1f, 0.45f), 1.6f, 900f),
        ("Лиловый свет", "Силы и порталы", new Vector3(0.62f, 0.35f, 1f), 1.8f, 900f),
        ("Слабый свет", "Чуть подсветить тёмный угол", LevelLight.DefaultSrgb, 0.5f, 700f),
    ];

    /// <summary>Things of the game that burn or shine by themselves: the torch, the lit fires, the lamps of the proctors.</summary>
    private static readonly (uint Id, string Word)[] Burning = [(31, "Факел"), (585, "Костёр"), (589, "Жаровня"), (1043, "Лампа"), (1044, "Лампа")];

    private IReadOnlyList<PaletteTile>? LightTiles()
    {
        EnsureItems();
        if (_itemGlobals is not { } globals || _game == null)
            return null;
        if (_lightTiles != null)
            return _lightTiles;
        var db = globals.Database;
        var list = new List<PaletteTile>();
        foreach (var (title, hint, srgb, intensity, range) in LightKinds)
        {
            list.Add(new PaletteTile
            {
                Key = "light|" + title, Title = title, Note = $"{hint} · сила {intensity:0.#}, {range / 100:0.#} м", Words = "свет лампа light",
                Picture = done =>
                {
                    done(PalettePictures.Light(srgb));
                    return () => { };
                },
                Tip = "Свет сам по себе: в игре видно, что он освещает, а не лампу. Цвет, сила и дальность — справа, когда он выбран",
                Put = at => AddLight(at, srgb, intensity, range) == null ? _status.Text ?? "" : null,
            });
        }
        foreach (var (id, word) in Burning.Where(b => db.Contains(b.Id)))
            list.Add(ItemTile(id, db.KindOf(id), ItemCatalog.Title(globals, id), $"горит в игре · G{id}", [], "", null, $"{db.Name(id)} {word} свет огонь", db, "burning", $"{word}\n{db.Name(id)}"));
        return _lightTiles = list;
    }

    // -------------------------------------------------- shapes, triggers, furniture, own things

    private IReadOnlyList<PaletteTile> ShapeTiles()
    {
        if (_game is not { } game)
            return [];
        var material = _lastMaterials.Sides;
        return ShapeKind.All.Select(s =>
        {
            Task<StageScene?> Scene(ModelLibrary library) => StageScene.Shape(library, game, s.Kind, material);
            return new PaletteTile
            {
                Key = "shape|" + s.Kind, Title = s.Title, Note = s.Hint, Scene = Scene, Picture = Pictured($"shape|{s.Kind}|{material}", Scene, keep: false),
                Tip = "Размеры, материал боков и верха — справа, когда форма стоит в сцене", Put = at => AddShape(s.Kind, at),
            };
        }).ToList();
    }

    private IReadOnlyList<PaletteTile> TriggerTiles()
    {
        PaletteTile Tile(string title, string hint, TriggerKind kind, bool checkpoint = false) => new()
        {
            Key = $"trigger|{kind}|{checkpoint}", Title = title, Caption = title, Note = hint, Words = "триггер зона",
            Picture = done =>
            {
                var c = LevelView.TriggerColour(kind);
                done(PalettePictures.Trigger(new Vector3(c.X, c.Y, c.Z)));
                return () => { };
            },
            Put = at => AddTrigger(kind, checkpoint, at) == null ? _status.Text ?? "" : null,
        };
        return
        [
            Tile("Контрольная точка", "Сохраняет игру, когда персонаж входит (как в exanima01)", TriggerKind.Script, checkpoint: true),
            Tile("Выход в другой уровень", "Персонаж входит — игра переводит его в выбранный уровень", TriggerKind.Exit),
            Tile("Точка прибытия", "Сюда игра ставит персонажа, пришедшего из другого уровня", TriggerKind.Arrival),
            Tile("Зона со скриптом", "Скрипт игры при входе (разговоры, события)", TriggerKind.Script),
            Tile("Воспоминание", "Событие GameEvent, пока персонаж внутри", TriggerKind.Memory),
            Tile("Тревога", "Игрок входит без пропуска — просыпаются спящие стражи в 8 м", TriggerKind.Alarm),
        ];
    }

    private static readonly (string Title, string Words)[] FurnitureGroups =
    [
        ("Лестницы и пандусы", AssetCatalog.StairsSearch),
        ("Огонь и свечи", "candle|brazier|fire|torch|lamp|chandel|sconce"),
        ("Мебель", "table|chair|bench|bed|shelf|shelv|cabinet|desk|stool|cupboard|wardrobe|throne|counter|bookcase|rack"),
        ("Бочки, ящики, посуда", "barrel|crate|box|chest|pot|vase|jar|urn|basket|sack|bucket|bottle|bowl|jug"),
        ("Камни и обломки", "rock|rubble|stone|debris|boulder|cobble|broken|brick"),
        ("Решётки, цепи, трубы", "grate|chain|cage|bars|pipe|gear|wheel|rail"),
        ("Кости и гробы", "bone|skull|corpse|coffin|sarco|tomb|grave|skel"),
        ("Прочее", ""),
    ];

    private PaletteTile FurnitureTile(AssetInfo a, string section)
    {
        var name = a.Path.Entry;
        var group = FurnitureGroups.FirstOrDefault(g => g.Words.Length > 0 && g.Words.Split('|').Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase))).Title ?? FurnitureGroups[^1].Title;
        var game = _game!;
        return new PaletteTile
        {
            Key = $"{section}|{name}", Title = a.Title ?? name, Note = section == "own" ? "ваша модель" : group.ToLowerInvariant(), Groups = [group], Words = name, Tag = a,
            Picture = done =>
            {
                void Got(AssetInfo _, Bitmap? b) => done(b);
                _thumbs.Request(a, Got);
                return () => _thumbs.Cancel(a, Got);
            },
            Scene = library => StageScene.File(library, game, a.Path, null),
            Put = at => AddToLevel(a.Path, at), OnWall = (at, wall) => AddToLevel(a.Path, at, wall),
        };
    }

    private IReadOnlyList<PaletteTile>? FurnitureTiles()
    {
        if (_assets.Catalog is not { } catalog || _game == null)
            return null;
        return _furnitureTiles ??= catalog.Items.Where(a => a.Kind == AssetKind.Model && !a.IsLevel && a.Path.Package.Equals(LevelScene.Library, StringComparison.OrdinalIgnoreCase))
            .Select(a => FurnitureTile(a, "furniture")).ToList();
    }

    private IReadOnlyList<PaletteTile>? OwnTiles()
    {
        if (ItemTiles() is not { } items || _assets.Catalog is not { } catalog)
            return null;
        return catalog.Items.Where(a => a.Kind == AssetKind.Model && GameData.IsOwn(a.Path.Package)).Select(a => FurnitureTile(a, "own"))
            .Concat(items.Where(t => t.Groups.Contains("Свои"))).ToList();
    }

    /// <summary>The library's lists follow a change (own items and models, the level, the game): what they were made of is forgotten.</summary>
    private void RefreshPalette(bool items = false, bool files = false)
    {
        if (_palette == null)
            return;
        if (items)
        {
            _itemTiles = null;
            _lightTiles = null;
            _objectTiles.Clear();
            _garmentOf = null;
        }
        if (files)
            _furnitureTiles = null;
        if (_leftTabs.SelectedItem == _itemsTab)
            _palette.Refresh();
    }

    /// <summary>The item of the game a garment's file is made for (its first): the file by itself has no colours.</summary>
    private uint? GarmentOf(string model)
    {
        if ((_itemGlobals ?? _globals) is not { } globals)
            return null;
        if (_garmentOf == null)
        {
            var db = globals.Database;
            var map = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in db.Entries.Where(e => (e.Kind & RdbPart.Apparel) != 0))
                if (db.Model(e.Id) is { Length: > 0 } m)
                    map.TryAdd(m, e.Id);
            _garmentOf = map;
        }
        return _garmentOf.TryGetValue(model, out uint id) ? id : null;
    }

    // ---------------------------------------------------------------- the right panel

    /// <summary>What the right panel shows: whatever was touched last — an object of the scene, a file of the game, a thing of the library.</summary>
    private enum RightSide
    {
        Scene,
        Files,
        Library,
    }

    private RightSide _rightShows;

    /// <summary>A tile's thing on the right: the stage, what it is, the button that puts it into the scene; an item — with its numbers.</summary>
    private void ShowTile(PaletteTile tile)
    {
        if (tile.Tag is ItemRow row)
        {
            ShowItem(row.Entry.Id);
            return;
        }
        _itemShown = 0;
        _stage?.Show(tile.Scene, tile.Key.StartsWith("light", StringComparison.Ordinal) ? "Свет видно только в сцене" : "Невидимая зона: в сцене — рамка");
        _itemPanel.Children.Clear();
        _itemPanel.Children.Add(Ui.Text(tile.Title, 16, Ui.Accent, Avalonia.Media.FontWeight.SemiBold));
        if (tile.Note.Length > 0)
            _itemPanel.Children.Add(Ui.Text(tile.Note, 12, Ui.Dim));
        var put = Ui.Button("＋ Добавить в сцену", () => PutTile(tile, null), "В середину 3D-вида. Точнее — перетащите плитку в нужное место");
        put.HorizontalAlignment = HorizontalAlignment.Left;
        put.IsEnabled = _doc != null;
        put.Margin = new Thickness(0, 4, 0, 4);
        _itemPanel.Children.Add(put);
        if (tile.Scene != null)
        {
            var blender = BlenderButton(() => StageToBlender(tile.Title));
            blender.HorizontalAlignment = HorizontalAlignment.Left;
            _itemPanel.Children.Add(blender);
        }
        if (tile.Tip != null)
            _itemPanel.Children.Add(Ui.Text(tile.Tip, 12, Ui.Dim));
        if (tile.Tag is int race)
        {
            var numbers = Ui.Button("Характеристики расы…", () => ShowRaces(race), "Скорость, здоровье, сила, масса — у всех существ этой расы");
            numbers.HorizontalAlignment = HorizontalAlignment.Left;
            _itemPanel.Children.Add(numbers);
        }
    }
}
