using System.Numerics;
using System.Text.RegularExpressions;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;

namespace Eck.Core.Levels.Island;

/// <summary>A place of the island worth going to: for pictures, tests and whoever asks where something is.</summary>
public sealed record IslandPlace(string Name, Vector3 At);

/// <summary>
/// The level the kit opens with (0.9.75, the user's point 59): an island of the size of a level of the game, 384 metres across, with a dead town on it. The player wakes on a beach by a wreck; a path leads up
/// past the house of a trader, the one living man there, to the gate of the town: a main street, a market, lanes, a tavern, a smithy, shops, a manor, a chapel, a graveyard and under a hill behind it the crypt,
/// whose stairs go on into the story (Exanima02). To the east a harbour, to the south-east a farm with a mill, to the west a forest with a pond, in the north ruins on a hill.
/// <para>
/// Nothing of the game is kept in the kit: the houses, the farm, the graves are taken out of the user's own copy of it while the level is made (<see cref="PieceSource"/>); the plan of the island is here.
/// The same seed gives the same bytes.
/// </para>
/// </summary>
public sealed partial class IslandLevel
{
    public const int Cells = 64;
    public const string Title = "Начальный уровень: остров";

    /// <summary>So many lamps may reach one cell: the game has room for twelve, the sun and the torches of people among them (eck_mend.c).</summary>
    public const int MostLamps = 8;

    private readonly GameData _game;
    private readonly LevelMaker _m;
    private readonly Random _random;
    private readonly Action<string> _tell;

    private IslandLevel(GameData game, LevelObjects.Globals globals, int seed, Action<string>? tell)
    {
        (_game, _tell, _random) = (game, tell ?? (_ => { }), new Random(seed));
        _m = new LevelMaker(game, globals, Cells, Cells, IslandPalette.Name, Grass);
    }

    /// <summary>The level as a file of the game (.rfc).</summary>
    public byte[] Level { get; private set; } = [];
    /// <summary>Its ground, as a project keeps it (<see cref="LevelGrounds"/>).</summary>
    public byte[] Ground { get; private set; } = [];
    public StandPlace Start { get; private set; } = new(default, 0);
    /// <summary>The morning after the wreck: a low sun, clouds, a haze over the sea.</summary>
    public LevelSky Sky { get; } = new() { Hour = 8.7f, Turn = 40, Clouds = 0.58f, Fog = 300, Wind = 0.5f };
    public List<IslandPlace> Places { get; } = [];
    public List<string> Notes { get; } = [];
    public int SeaCells { get; private set; }
    public LevelMaker Maker => _m;

    /// <summary>Makes the island; <paramref name="tell"/> hears what is being done, for a line of progress.</summary>
    public static IslandLevel Make(GameData game, LevelObjects.Globals globals, int seed = 1, Action<string>? tell = null)
    {
        var island = new IslandLevel(game, globals, seed, tell);
        island.Build();
        return island;
    }

    private void Build()
    {
        _tell("дома и склеп");
        PutHouses();
        for (int r = 1; r < Cells - 1; r++)
            for (int c = 1; c < Cells - 1; c++)
                _m.Open(c, r);
        PutTownWall();
        _m.Join(_random);
        PutWindows();

        _tell("берег, холмы и река");
        MakeShore();
        var houses = _m.Pieces.SelectMany(p => p.Cells.Values).ToList();
        _walls = AwayFrom(houses);
        // where the land has to be level: at the houses, in the town, on the quay, before the trader's door and the crypt's
        var level = houses.Where(c => _m.Pieces[_m.OwnerOf(c.Column, c.Row) - 1].Name != Crypt).ToHashSet();
        void Flat(int c0, int r0, int c1, int r1)
        {
            for (int r = r0; r <= r1; r++)
                for (int c = c0; c <= c1; c++)
                    level.Add((c, r));
        }
        Flat(TownColumn, TownRow, TownColumn + TownColumns - 1, TownRow + TownRows - 1);
        Flat(44, 21, 48, 30);
        Flat(49, 25, 49, 28);
        Flat(24, 45, 30, 45);
        Flat(18, 7, 19, 7);
        _built = AwayFrom(level);
        LayWays();
        var ways = _ways.Select(w => w.Line).ToList();
        _road = new Map((x, z) => ways.Min(w => ToLine(w, new Vector2(x, z))));
        GrowWoods();
        RaiseLand();
        _tell("луга, пески и дороги");
        PaintLand();

        _tell("ферма, кладбище и посёлок");
        PutCountries();
        DigRiver();
        // walls of bare earth, where the places of the game's level had rocks before them: the quay and the cliffs of the shore stay
        Notes.Add($"осыпалось {_m.Ground.Ease(1.15f, (gx, gz) => MayFall(gx, gz))} точек земли");
        PaintSlopes();
        PaintTown();
        PaintFields();
        PaintWays();
        foreach (var (c, r, radius) in new[] { (31.4f, 34.6f, 210f), (32.6f, 21.4f, 190f), (34.9f, 27.2f, 170f), (26.4f, 27.4f, 200f), (22.4f, 20.6f, 170f), (38.6f, 34.7f, 180f), (41.2f, 26.6f, 160f) })
            Puddle(c, r, radius);

        PaintUnderHill();
        // the houses have the floors they had
        _m.PutFloors();

        _tell("улицы и гавань");
        DressTown();
        DressHarbour();
        DressBeach();
        DressTraderYard();
        DressLand();
        DressFields();
        DressHill();
        DressChapel();
        LightHouses();

        _tell("лес и травы");
        Plant();
        Litter();

        _tell("крыши");
        PutRoofs();
        CopeWalls();

        _tell("жители и вещи");
        Settlers();

        _m.Settle();
        Notes.Add($"убрано лишних огней {_m.ThinLamps(MostLamps)}");
        Finish();
    }

    /// <summary>The farm with its mill, the graveyard, the hamlet: open country of the game's own level of the surface (exanima67).</summary>
    private void PutCountries()
    {
        var land = _m.Source("exanima67");
        // the walls of the canyons they lie in stay behind: what is higher (or lower) than the place itself
        Func<float, float, float> Between(float low, float high, float soft) => (c, r) =>
        {
            float h = land.HeightAt(c, r);
            return Smooth(low - soft, low, h) * Smooth(high + soft, high, h);
        };
        // a paint of that level's own set
        var paints = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["mat farm a"] = Field };
        var rocks = new Regex("^(rockcliff|rockfc|rock wall|rockceil|cave|bridge wdkam|treed|bushd|treeroot)", RegexOptions.IgnoreCase);
        _m.PutCountry("Ферма", land, 28.7f, 48.9f, 43.8f, 58.6f, 37.7f, 41.4f, 0, new CountryOptions { Lift = 762, Feather = 1.1f, Mask = Between(-1100, -690, 110), Leave = rocks, Paints = paints });
        _m.PutCountry("Кладбище", land, 18.3f, 21.9f, 25.8f, 31, 18.3f, 6.9f, 0, new CountryOptions { Lift = 352, Feather = 0.9f, Mask = Between(-700, -300, 130), Leave = rocks, Paints = paints });
        _m.PutCountry("Посёлок", land, 45.9f, 38, 54.4f, 46.2f, 13.2f, 41.4f, 0, new CountryOptions { Lift = 528, Feather = 1.2f, Mask = Between(-700, -470, 90), Leave = rocks, Paints = paints });
    }

    private void Finish()
    {
        _tell("вода и земля");
        var file = _m.Ground.ToFile(Notes);
        var ground = Eck.Core.Levels.Ground.Made(file);
        _tell("море и пруд");
        SeaCells = LayWater(ground);
        _tell("упаковка земли");
        Ground = ground.Changes(null);
        _tell("файл уровня");
        _m.Environment ??= _game.ReadModel(StoryStart.Level).Chunks.OfType<RfcRawTopChunk>().First(c => c.Type == RfcChunkTypes.Environment);
        var level = _m.ToFile();
        // the room for hills and for the sea floor: what people walk on, what the light of the level reaches (from 1000 down to −280: LevelHeights.LightDeep)
        new LevelHeights(1930, -620, 1000).Write(level);
        Level = RfcWriter.Write(level);
        Notes.AddRange(_m.Notes);
        Notes.Add($"мебели {_m.Furniture.Count}, вещей {_m.Things.Count}, существ {_m.Creatures.Count}, огней {_m.Lights.Count}, своих сеток {_m.Meshes.Count}, клеток моря {SeaCells}");
    }
}
