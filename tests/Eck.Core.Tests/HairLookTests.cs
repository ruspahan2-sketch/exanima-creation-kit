using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Levels;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Hair and beards of the characters (<see cref="HairLook"/>, 0.9.45).</summary>
public class HairLookTests(ITestOutputHelper output)
{
    /// <summary>A v7 character record of the least length the readers take, everything else zero.</summary>
    private static byte[] Record(GameData game) =>
        LevelScene.FindLevels(game).Select(l => { try { return new LevelDocument(l, game.Read(l)).CreatureBase; } catch (InvalidDataException) { return null; } })
            .OfType<CreatureBase>().SelectMany(b => b.Entries.Where(e => e.Size > 0).Select(e => b.Record(e.Id)!))
            .First(r => CharacterLook.Read(r) is { RaceId: 1 } && HairLook.Read(r) is { Style: > 0 });

    [SkippableFact]
    public void The_games_people_name_hair_and_beards_the_game_has()
    {
        using var game = GameData.Open(RealGame.Require());
        var styles = HairLook.Styles(game);
        Assert.Equal(12, styles.Count);
        var races = RaceTable.Load(game);
        Assert.True(races[1].HasHair && races[1].HasBeard);
        int people = 0, haired = 0, bearded = 0, others = 0;
        foreach (var path in LevelScene.FindLevels(game))
        {
            CreatureBase? b;
            try { b = new LevelDocument(path, game.Read(path)).CreatureBase; }
            catch (InvalidDataException) { continue; }
            foreach (var r in b?.Entries.Where(e => e.Size > 0).Select(e => b.Record(e.Id)!) ?? [])
            {
                if (CharacterLook.Read(r) is not { } look || HairLook.Read(r) is not { } hair)
                    continue;
                Assert.Equal(hair, look.Hair);
                if (look.RaceId != 1)
                {
                    others += hair.Style != 0 && races.GetValueOrDefault(look.RaceId)?.HasHair == true ? 1 : 0;
                    continue;
                }
                people++;
                Assert.InRange(hair.Style, 0, styles.Count);
                Assert.InRange(hair.Beard, 0, HairLook.Beards);
                if (hair.Style > 0)
                {
                    haired++;
                    Assert.Equal(styles[hair.Style - 1], hair.Model(game)!.Value.Entry);
                }
                else
                {
                    Assert.Null(hair.Model(game));
                }
                if (look.Female)
                    Assert.Equal(0, hair.Beard);
                bearded += look.BeardFor(races[1]) > 0 ? 1 : 0;
            }
        }
        output.WriteLine($"людей {people}, с причёской {haired}, с бородой {bearded}; других рас с волосами {others}; расы с волосами: {string.Join(", ", races.Values.Where(x => x.HasHair).Select(x => x.Name))}; с бородой: {string.Join(", ", races.Values.Where(x => x.HasBeard).Select(x => x.Name))}");
        Assert.True(haired > 50 && bearded > 10);
        // every style: one model for a bare head, one for under a helmet, both in the head's frame
        foreach (var s in styles)
        {
            var nodes = game.ReadModel(new AssetPath(HairLook.Package, s)).Nodes.Where(n => n.Mesh != null).ToList();
            Assert.Single(nodes, n => HairLook.UnderHelmet(n.Name.Text));
            Assert.Single(nodes, n => !HairLook.UnderHelmet(n.Name.Text));
        }
        foreach (bool curly in new[] { false, true })
        {
            var (c, n, g) = HairLook.Textures(curly);
            Assert.All(new[] { c, n, g }, name => Assert.NotNull(game.FindTextureFile(name)));
        }
    }

    [SkippableFact]
    public void A_record_gets_another_hair_and_nothing_else_changes()
    {
        using var game = GameData.Open(RealGame.Require());
        var r = Record(game);
        var hair = HairLook.Read(r)!;
        Assert.Equal(r, hair.Write(r));
        var other = new HairLook(12, !hair.Curly, 10, 20, 30, hair.Beard == 6 ? 0 : 6);
        var w = other.Write(r);
        Assert.Equal(other, HairLook.Read(w));
        var changed = Enumerable.Range(0, r.Length).Where(i => r[i] != w[i]).ToList();
        Assert.All(changed, i => Assert.True(i is 60 or 64 or 65 or 66 or 94));
        var before = CharacterLook.Read(r)!;
        Assert.Equal(before with { Hair = other }, CharacterLook.Read(w));
        Assert.Equal(BodyBuild.Read(r), BodyBuild.Read(w));
        Assert.Throws<ArgumentOutOfRangeException>(() => (other with { Beard = 7 }).Write(r));
        Assert.Throws<ArgumentOutOfRangeException>(() => (other with { Style = -1 }).Write(r));
        Assert.Throws<InvalidDataException>(() => other.Write(new byte[200]));
    }

    [SkippableFact]
    public void Another_race_is_one_byte_of_the_record()
    {
        using var game = GameData.Open(RealGame.Require());
        var r = Record(game);
        foreach (int race in RaceTable.Load(game).Keys)
        {
            var w = CharacterLook.WithRace(r, race);
            Assert.Equal(CharacterLook.Read(r)! with { RaceId = race }, CharacterLook.Read(w));
            Assert.All(Enumerable.Range(0, r.Length).Where(i => r[i] != w[i]), i => Assert.Equal(93, i));
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => CharacterLook.WithRace(r, 0));
        Assert.Throws<InvalidDataException>(() => CharacterLook.WithRace(new byte[200], 1));
    }

    [Fact]
    public void The_colour_goes_from_dark_to_light_and_greys()
    {
        static float Luma(Vector3 c) => c.X * 0.299f + c.Y * 0.587f + c.Z * 0.114f;
        static float Spread(Vector3 c) => MathF.Max(c.X, MathF.Max(c.Y, c.Z)) - MathF.Min(c.X, MathF.Min(c.Y, c.Z));
        var brown = new HairLook(1, false, 0, 128, 0, 0);
        var (dark, _) = (brown with { Light = 0 }).Colours();
        var (middle, highlight) = brown.Colours();
        var (light, _) = (brown with { Light = 255 }).Colours();
        output.WriteLine($"тёмные {dark}, средние {middle}, светлые {light}, блик {highlight}");
        Assert.True(Luma(dark) < Luma(middle) && Luma(middle) < Luma(light));
        Assert.True(middle.X > middle.Y && middle.Y > middle.Z);         // brown
        var (grey, _) = (brown with { Grey = 255 }).Colours();
        Assert.True(Spread(grey) < Spread(middle) * 0.5f);
        // the first highlight's colour is 1.3 times brighter on straight hair (the game's constant)
        Assert.Equal((brown with { Curly = true }).Colours().Specular.X * 1.3f, highlight.X, 4);
        // the hue runs along the game's three shades and comes back to the first
        Assert.Equal((brown with { Hue = 0 }).Colours().Diffuse.X, (brown with { Hue = 255 }).Colours().Diffuse.X, 4);
        Assert.NotEqual((brown with { Hue = 0 }).Colours().Diffuse.X, (brown with { Hue = 170 }).Colours().Diffuse.X, 3);
        // a rotten body's hair is darker, greyer, thinner and dull
        Assert.True(Spread(brown.Colours(1).Diffuse) < Spread(middle));
        Assert.Equal(0.9f, HairLook.Gloss(0), 4);
        Assert.Equal(0.5f, HairLook.Gloss(1), 4);
        Assert.Equal(1f, HairLook.Thickness(0), 4);
        Assert.Equal(0.1225f, HairLook.Thickness(1), 4);
    }

    [SkippableFact]
    public void A_beard_is_painted_on_the_chin_of_the_skin_only()
    {
        using var game = GameData.Open(RealGame.Require());
        const int size = 256;
        var skin = new byte[size * size * 4];
        Array.Fill(skin, (byte)200);
        for (int beard = 1; beard <= HairLook.Beards; beard++)
        {
            var painted = (byte[])skin.Clone();
            SkinPainter.Beard(painted, size, size, BeardPaint.Load(game, beard, new HairLook(1, false, 0, 60, 0, beard).BeardColour));
            int inside = 0, outside = 0;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    if (painted[(y * size + x) * 4] != 200)
                        _ = x < size / 4 && y < size / 4 ? inside++ : outside++;
            output.WriteLine($"борода {beard}: закрашено {inside} точек из {size * size / 16}");
            Assert.Equal(0, outside);
            Assert.True(inside > 20);           // the sixth is only a tuft
            Assert.True(Enumerable.Range(0, painted.Length).All(i => i % 4 != 3 || painted[i] == 200));   // alpha stays
        }
    }
}
