using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Core.Playtest;
using Xunit;

namespace Eck.Core.Tests;

/// <summary>Water (0.9.72, the user's point 58): the map of it the view and the module draw by, the file the module reads, seas and pools of the brush.</summary>
public class WaterTests
{
    private const int T = LevelTerrain.TileQuads;

    private static RfcGridChunk Grid(int size)
    {
        var g = new RfcGridChunk { Width = size, Height = size, Walls = new uint[size * size], Variants = new uint[size * size], Sets = new uint[size * size] };
        for (int i = 0; i < size * size; i++)
            g.Walls[i] = GridBrush.Built | LevelTerrain.TerrainCell;
        return g;
    }

    /// <summary>The vertices of a cell of a ground that rises along X: <paramref name="slope"/> cm to a centimetre, nought in the middle of the level.</summary>
    private static Func<int, int, float[]?> Slope(RfcGridChunk grid, float slope) => (c, r) =>
    {
        var middle = grid.CellCentre(c, r);
        var h = new float[(T + 1) * (T + 1)];
        for (int z = 0; z <= T; z++)
            for (int x = 0; x <= T; x++)
                h[z * (T + 1) + x] = (middle.X - 300 + x * 20) * slope;
        return h;
    };

    private static Dictionary<(int, int), Pool> Everywhere(RfcGridChunk grid, bool sea, Func<int, int, bool>? where = null)
    {
        var pools = new Dictionary<(int, int), Pool>();
        for (int r = 0; r < grid.Height; r++)
            for (int c = 0; c < grid.Width; c++)
                if (where?.Invoke(c, r) != false)
                    pools[(c, r)] = new Pool(0, sea);
        return pools;
    }

    [Fact]
    public void The_map_tells_how_deep_it_is_how_far_the_shore_and_how_strong_the_waves()
    {
        var grid = Grid(8);
        // the west half lies under the sea: a beach of ten centimetres to a metre
        var map = WaterMap.Of(grid, Everywhere(grid, sea: true), Slope(grid, 0.1f))!;
        Assert.Equal((8 * T + 1, 8 * T + 1), (map.Width, map.Height));
        var out_ = map.At(-1000, 130)!.Value;
        Assert.Equal(100, out_.X, 0.6f);
        Assert.InRange(out_.Y, 960, 1010);
        Assert.Equal(1, out_.Z, 0.01f);
        Assert.Equal(WaterMap.ThingReach, out_.W);
        var land = map.At(700, -500)!.Value;
        Assert.Equal(-70, land.X, 0.6f);
        Assert.InRange(land.Y, -710, -690);
        // near the shore it is exact: the foam lies on its line
        Assert.InRange(map.At(-30, 0)!.Value.Y, 27, 33);
        Assert.InRange(map.At(30, 0)!.Value.Y, -33, -27);
        Assert.Null(map.At(5000, 0));

        var pool = WaterMap.Of(grid, Everywhere(grid, sea: false), Slope(grid, 0.1f))!;
        Assert.Equal(0, pool.At(-1000, 130)!.Value.Z);
        // a sea nobody could get lost in has small waves
        var bay = WaterMap.Of(grid, Everywhere(grid, sea: true, (c, r) => c is 3 && r is 3 or 4), Slope(grid, 0.1f))!;
        Assert.InRange(bay.At(-250, 0)!.Value.Z, 0.15f, 0.6f);
        Assert.Null(WaterMap.Of(grid, new Dictionary<(int, int), Pool>(), Slope(grid, 0.1f)));
        // something stands in it
        var rock = WaterMap.Of(grid, Everywhere(grid, sea: true), Slope(grid, 0.1f), [new Vector2(-800, 200), new Vector2(-790, 200)])!;
        Assert.InRange(rock.At(-800, 200)!.Value.W, 0, 10);
        Assert.InRange(rock.At(-700, 200)!.Value.W, 80, 101);
        Assert.Equal(WaterMap.ThingReach, rock.At(-100, 200)!.Value.W);
    }

    /// <summary>A sea over cells that are not built — the rim of a level — is deep, and goes on so to the horizon; a pool there is none.</summary>
    [Fact]
    public void A_sea_over_cells_without_ground_is_deep()
    {
        var grid = Grid(8);
        var steep = Slope(grid, 1.5f);
        float[]? Heights(int c, int r) => c == 1 ? null : steep(c, r);
        var sea = WaterMap.Of(grid, Everywhere(grid, sea: true, (c, _) => c < 5), Heights)!;
        var pool = WaterMap.Of(grid, Everywhere(grid, sea: false, (c, _) => c < 5), Heights)!;
        var at = grid.CellCentre(1, 4);
        Assert.Equal(WaterMap.Deepest, sea.At(at.X, at.Y)!.Value.X);
        Assert.True(sea.At(at.X, at.Y)!.Value.Y > 0, "out on the sea");
        Assert.Equal(WaterMap.Dry, pool.At(at.X, at.Y)!.Value.X);
    }

    /// <summary>The file as <c>Load</c> of eck_water.c goes through it.</summary>
    [SkippableFact]
    public void The_file_of_the_module_holds_all_it_reads_in_its_order()
    {
        WholeKit.Require();
        var grid = Grid(8);
        // far out the bottom is flat and deep: such cells take one sample
        var steep = Slope(grid, 1.5f);
        var map = WaterMap.Of(grid, Everywhere(grid, sea: true, (c, _) => c < 5), steep)!;
        var file = WaterMap.File([(7u, map)], new Dictionary<string, float> { ["my raft"] = 0.4f })!;
        int at = 0;
        uint U() => BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan((at += 4) - 4));
        float F() => BinaryPrimitives.ReadSingleLittleEndian(file.AsSpan((at += 4) - 4));
        Assert.Equal(0x31545745u, U());
        int n = (int)U();
        var look = Encoding.ASCII.GetString(file, at, n);
        at += n;
        Assert.Contains("Water wtrAt(vec2 at)", look);
        Assert.Equal(look.Count(c => c == '{'), look.Count(c => c == '}'));
        Assert.DoesNotContain("//", look);
        n = (int)U();
        Assert.Contains("vec4 wtrWaves(vec2 texel)", Encoding.ASCII.GetString(file, at, n));
        at += n;
        int waves = (int)U();
        Assert.Equal(WaterWaves.Count, waves);
        for (int set = 0; set < 3; set++)
        {
            float all = 0;
            for (int i = 0; i < waves; i++)
            {
                float x = F(), z = F(), lean = F(), start = F();
                // whole numbers of waves lie in the picture, and none of them is too short for its texels
                Assert.Equal((MathF.Round(x), MathF.Round(z)), (x, z));
                Assert.InRange(MathF.Sqrt(x * x + z * z), 1, WaterWaves.Side / 2.5f);
                Assert.InRange(start, 0, 2 * MathF.PI);
                all += lean * lean;
            }
            // together they lean the water by 1 either way
            Assert.Equal(4, all, 0.01f);
        }
        Assert.DoesNotContain(look, c => c > 126);
        int words = (int)U();
        Assert.Equal(3, words);
        for (int i = 0; i < words * 2; i++)
        {
            n = (int)U();
            Assert.InRange(n, 5, 120);
            // Russian, then English
            Assert.Equal(i % 2 == 0, file.AsSpan(at, n).IndexOfAnyExceptInRange((byte)0, (byte)127) >= 0);
            at += n;
        }
        int floats = (int)U();
        Assert.InRange(floats, 1000, 5000);
        var names = new List<string>();
        for (int i = 0; i < floats; i++)
        {
            names.Add(Encoding.Latin1.GetString(file, at, 16));
            at += 16;
            Assert.InRange(F(), 0.05f, 1.2f);
        }
        // the module looks names up by halves: byte by byte, one after another
        Assert.True(names.Zip(names.Skip(1)).All(p => string.CompareOrdinal(p.First, p.Second) < 0));
        Assert.Contains("my raft".PadRight(16, '\0'), names);
        Assert.Contains("torcha02".PadRight(16, '\0'), names);
        int sounds = (int)U();
        var kinds = new List<string>();
        for (int i = 0; i < sounds; i++)
        {
            kinds.Add(Encoding.ASCII.GetString(file, at, 16).TrimEnd('\0'));
            at += 16;
            Assert.InRange((int)U(), 8000, 48000);
            n = (int)U();
            uint kind = U();
            int channels = (int)(kind & 0xFF), bits = (int)(kind >> 8), bytes = (int)U();
            Assert.InRange(channels, 1, 2);
            // what is short lies there as it is, what goes round and round — four bits a sample, a channel after another
            bool goesRound = kinds[^1] is "surf" or "lake" or "brook" or "under";
            bool packed = goesRound || kinds[^1].StartsWith("wave", StringComparison.Ordinal);
            Assert.InRange(n, 1000, goesRound ? 8_000_000 : 400_000);
            Assert.Equal(packed ? 4 : 16, bits);
            Assert.Equal(packed ? (n + 1) / 2 * channels : n * channels * 2, bytes);
            // (the game places a sound in the level only when it has one channel)
            Assert.True(goesRound || channels == 1, kinds[^1]);
            at += bytes;
        }
        foreach (var kind in new[] { "plunge", "splash", "drop", "step", "wade", "slosh", "bubble", "rise", "choke", "wave" })
            Assert.InRange(kinds.Count(k => k.StartsWith(kind, StringComparison.Ordinal)), 1, 15);
        foreach (var kind in new[] { "surf", "lake", "brook", "under" })
            Assert.Single(kinds, kind);
        Assert.Equal(1u, U());
        Assert.Equal((7u, 5u, 8u), (U(), U(), U()));
        Assert.Equal((-2400f, -2400f), (F(), F()));
        int cells = (int)U(), flat = 0;
        Assert.Equal(40, cells);
        for (int i = 0; i < cells; i++)
        {
            int c = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(at)), r = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(at + 2));
            Assert.Equal(0, BinaryPrimitives.ReadSingleLittleEndian(file.AsSpan(at + 4)));
            Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(at + 8)));
            bool one = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(at + 10)) == 1;
            at += 12;
            // the depth of its first sample, tenths of a centimetre
            float deep = BinaryPrimitives.ReadInt16LittleEndian(file.AsSpan(at)) * 0.1f;
            Assert.Equal(Math.Clamp((2400 - c * 600) * 1.5f, WaterMap.Dry, WaterMap.Deepest), deep, 0.11f);
            Assert.InRange(r, 0, 7);
            flat += one ? 1 : 0;
            at += one ? 6 : T * T * 6;
        }
        Assert.Equal(file.Length, at);
        Assert.Null(WaterMap.File([]));
    }

    [SkippableFact]
    public void The_module_and_the_kit_hold_the_same_numbers()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "src", "Eck.Runtime", "eck_water.c")))
            root = root.Parent;
        Skip.If(root == null, "исходников модуля рядом нет");
        string Read(string name) => File.ReadAllText(Path.Combine(root!.FullName, "src", "Eck.Runtime", name));
        float Of(string text, string name) => float.Parse(Regex.Match(text, $@"#define {name} ([0-9.]+)").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        string water = Read("eck_water.c"), draw = Read("eck_water_draw.c"), head = Read("eck_water_draw.h");
        Assert.Equal(WaterMap.Side, Of(head, "WATER_SIDE"));
        Assert.Equal(GroundWater.RunsUp, Of(water, "RUNS_UP"));
        Assert.Equal(GroundWater.Covers, Of(draw, "COVERS"));
        Assert.Equal(GroundWater.Phases, Of(draw, "CELLS"));
        Assert.Equal(GroundWater.Sets, Of(draw, "SETS"));
        foreach (var picture in new[] { GroundWater.Colour, GroundWater.Waves, GroundWater.Gloss })
            Assert.Contains($"\"{picture}\"", draw);
        // what the shader is given and what it asks for
        foreach (Match m in Regex.Matches(WaterMap.Plain(WaterMap.Look), @"\buWtr\w+"))
            Assert.Contains(m.Value, draw);
        foreach (var name in new[] { WaterMap.ModuleFile, "plunge", "drop", "wade", "bubble", "choke" })
            Assert.Contains(name, water);
    }

    [Fact]
    public void The_sheets_of_a_level_tell_its_water_again_and_a_ground_keeps_which_is_a_sea()
    {
        var ground = Ground.New(Grid(8), "Seaside")!;
        ground.SetPool(1, 2, -12);
        Assert.Equal(1, ground.Changes(null)[4]);
        ground.SetPool(5, 6, 0, sea: true);
        var kept = ground.Changes(null);
        // a kit up to 0.9.71 must not take a sea for a pool: another format
        Assert.Equal(2, kept[4]);
        var again = Ground.Apply(null, kept);
        Assert.True(again.SameAs(ground));
        Assert.Equal(new Pool(-12), again.Pools[(1, 2)]);
        Assert.Equal(new Pool(0, true), again.Pools[(5, 6)]);
        Assert.False(again.Pools[(1, 2)].Sea);

        // a sheet knows its place in the pictures all share: eight cells on another set of them lies there, sixteen cells on it is the same again
        var grid = Grid(40);
        Assert.Equal(GroundWater.ModelOf(grid, 3, 4, false), GroundWater.ModelOf(grid, 19, 20, false));
        Assert.NotEqual(GroundWater.ModelOf(grid, 3, 4, false), GroundWater.ModelOf(grid, 11, 4, false));
        Assert.NotEqual(GroundWater.ModelOf(grid, 3, 4, false), GroundWater.ModelOf(grid, 4, 4, false));
        // (the middle of the level is the corner of the first of them)
        Assert.Equal((0, 1, 2, 3), (GroundWater.SetOf(GroundWater.ModelOf(grid, 20, 20, true)), GroundWater.SetOf(GroundWater.ModelOf(grid, 28, 27, true)),
            GroundWater.SetOf(GroundWater.ModelOf(grid, 27, 28, true)), GroundWater.SetOf(GroundWater.ModelOf(grid, 19, 19, true))));
        Assert.Equal(6, GroundWater.Pictures([GroundWater.ModelOf(grid, 20, 20, true), GroundWater.ModelOf(grid, 21, 20, false), GroundWater.ModelOf(grid, 28, 20, true)]).Count());
        Assert.Equal(true, GroundWater.IsSea(GroundWater.ModelOf(grid, 3, 4, true)));
        Assert.Equal(false, GroundWater.IsSea(GroundWater.ModelOf(grid, 3, 4, false)));
        Assert.Equal(false, GroundWater.IsSea("eckwater"));
        Assert.Null(GroundWater.IsSea(GroundWater.Colour + 0));
        Assert.Null(GroundWater.IsSea("barrel wd a01"));
        Assert.True(GroundWater.SheetOf(new Pool(5, true)) > GroundWater.SheetOf(new Pool(5)));
        var model = RfcReader.Parse(GroundWater.ModelFile("ecksea37"));
        Assert.Equal(["eckwater0"], model.Materials.Select(m => m.Name.Text));
        Assert.Equal(["eckwater3"], RfcReader.Parse(GroundWater.ModelFile("eckwater9c")).Materials.Select(m => m.Name.Text));
    }

    [Fact]
    public void The_brush_pours_a_sea_with_a_beach_and_a_pool_with_a_bank()
    {
        var grid = Grid(8);
        Ground Poured(bool sea)
        {
            var ground = Ground.New(grid, "Seaside")!;
            var stroke = new GroundStroke(ground, grid);
            stroke.Pour(new Vector2(0, 0), 900, 200, -24, null, sea);
            Assert.NotNull(stroke.End());
            return ground;
        }
        var (pool, sea) = (Poured(false), Poured(true));
        Assert.All(pool.Pools.Values, p => Assert.Equal(new Pool(-24), p));
        Assert.All(sea.Pools.Values, p => Assert.Equal(new Pool(-24, true), p));
        // both as deep in the middle, the sea goes down slower
        Assert.Equal(pool.HeightAt(0, 0), sea.HeightAt(0, 0), 1f);
        Assert.True(sea.HeightAt(450, 0) > pool.HeightAt(450, 0) + 60);
        // the waves run up the shore: the sheets of a sea reach over dry land a palm high
        Assert.True(sea.Pools.Count >= pool.Pools.Count);
    }

    [SkippableFact]
    public void What_stands_in_the_water_cuts_it_and_what_floats_is_of_wood()
    {
        using var game = GameData.Open(RealGame.Require());
        var known = game.Package("Objects.rpk").Entries.Select(e => e.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        known.UnionWith(game.Package("Objlib.rpk").Entries.Select(e => e.Name));
        // (a row for each: a model that is not there would never be asked for)
        Assert.True(WaterMap.Floats.Keys.Count(known.Contains) > WaterMap.Floats.Count * 9 / 10);
        Assert.True(WaterMap.Floats["torcha02"] < 1 && WaterMap.Floats["rowboat a01"] < 0.5f);
        Assert.DoesNotContain("falchiona1", WaterMap.Floats.Keys);
        var grid = Grid(8);
        var pools = Everywhere(grid, sea: false);
        const string rock = "boulder tnk2 a02";
        var rims = WaterRims.Of(game, [(rock, Matrix4x4.CreateTranslation(-900, 50, 100)), (rock, Matrix4x4.CreateTranslation(1300, 600, 100)), ("rowboat a01", Matrix4x4.CreateTranslation(300, -20, -900))], grid, pools);
        Assert.NotEmpty(rims);
        // the rock over the water leaves no mark, nor does a boat, which will float; the other — a ring as wide as it is
        Assert.All(rims, p => Assert.InRange(Vector2.Distance(p, new Vector2(-900, 100)), 5, 500));
    }

    [SkippableFact]
    public void A_copy_gets_the_water_of_its_levels()
    {
        using var game = GameData.Open(RealGame.Require());
        var level = new AssetPath("Resource.rpk", "exanima01.rfc");
        var doc = new LevelDocument(level, game.Read(level));
        doc.TakeGround(LevelGrounds.Load(game, level, null, out var file, out _), file);
        var at = new Vector2(8100, 3920);
        var stroke = new GroundStroke(doc.Ground!, doc.Grid!);
        stroke.Pour(at, 250, 120, doc.Ground!.HeightAt(at.X, at.Y) - 12, null);
        doc.SetGround(stroke.End()!, "Лужа");
        var poured = GroundWater.Pour(doc.Write(), doc.Ground!);
        var built = new List<BuiltLevel> { new("", level, poured, 0), new("", new AssetPath("Resource.rpk", "exanima01.rft"), doc.Ground!.Write(), 0) };
        var water = WaterMap.FileOf(game, built);
        Assert.NotNull(water);
        var map = WaterMap.OfLevel(game, poured, doc.Ground!.Write())!;
        Assert.InRange(map.At(at.X, at.Y)!.Value.X, 90, 125);
        Assert.Equal(doc.Ground.Pools.Count, map.Pools.Count);
        // no water — no file
        Assert.Null(WaterMap.FileOf(game, [new BuiltLevel("", level, doc.Write(), 0)]));
        Assert.Same(water, WaterMap.With(null, water)![WaterMap.ModuleFile]);
        Assert.Null(WaterMap.With(null, null));
    }
}
