using System.Buffers.Binary;
using Eck.Core.Abilities;
using Eck.Core.Assets;
using Eck.Core.Fonts;
using Eck.Core.Formats.Rfi;
using Eck.Core.Game;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Core.Mods;
using Eck.Core.Playtest;
using Eck.Core.Powers;
using Eck.Core.Projects;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Russian letters in the font of a copy (<see cref="RussianLetters"/>, 0.9.52), and the game with the community's Russian translation.</summary>
public sealed class RussianLettersTests(ITestOutputHelper output)
{
    private static byte[] Masks(RfiTexture t)
    {
        var level = t.Level(0);
        return t.Data.AsSpan(level.Offset, level.Size).ToArray();
    }

    /// <summary>The mask of a letter, rows from the bottom as the file has them.</summary>
    private static byte[] Cell(RfiTexture t, byte[] masks, int code)
    {
        int w = t.Width / 16, h = t.Height / 16, x = code % 16 * w, y = code / 16 * h;
        var cell = new byte[w * h];
        for (int row = 0; row < h; row++)
            masks.AsSpan((y + row) * t.Width + x, w).CopyTo(cell.AsSpan(row * w));
        return cell;
    }

    [SkippableFact]
    public void The_font_of_a_copy_gets_russian_letters_and_keeps_its_own()
    {
        var install = RealGame.Require();
        using var game = GameData.Open(install);
        Assert.Null(RussianLetters.Problem(game));
        var patches = RussianLetters.Patches(game);
        Assert.Equal(11, patches.Count);
        var exe = File.ReadAllBytes(install.ExePath);
        // the widths are of the font whose name stands before them (till 0.9.58 they went to the record before it)
        Assert.All(patches.Where(p => p.Id.StartsWith('W')), p => Assert.Contains("font" + p.Id[1..] == "font24r" ? "fontbase24r" : p.What.Split(' ')[^1],
            System.Text.Encoding.ASCII.GetString(exe, (int)p.Offset - 0x10, 16), StringComparison.OrdinalIgnoreCase));
        Assert.Null(ExePatching.Check(exe, [.. GameFixes.Patches(), .. StartPoint.AsIs(false, false), .. RuntimeModule.LoadItself, .. patches]));
        var copy = (byte[])exe.Clone();
        foreach (var p in patches)
            p.Patched.CopyTo(copy, p.Offset);
        // the copy is still the build with these put back, and the kit knows it
        Assert.Null(ExePatching.Check(copy, patches));

        var before = GameFontSource.EmbeddedTextures(exe).Where(t => t.Texture.Format == RfiPixelFormat.A8).ToList();
        var after = GameFontSource.EmbeddedTextures(copy).Where(t => t.Texture.Format == RfiPixelFormat.A8).ToList();
        Assert.Equal(5, after.Count);
        var usual = Enumerable.Range(0x20, 0x5F).Concat([0x85, 0x96, 0x97, 0xAB, 0xBB]).ToList();
        for (int i = 0; i < 5; i++)
        {
            Assert.Equal((before[i].Offset, before[i].Texture.Width, before[i].Texture.Height), (after[i].Offset, after[i].Texture.Width, after[i].Texture.Height));
            Assert.False(PixelFont.FromTexture(before[i].Texture).HasCyrillic);
            Assert.True(PixelFont.FromTexture(after[i].Texture).HasCyrillic);
            byte[] old = Masks(before[i].Texture), now = Masks(after[i].Texture);
            Assert.All(usual, c => Assert.Equal(Cell(before[i].Texture, old, c), Cell(after[i].Texture, now, c)));
            // every Russian letter is there, no two alike but those that look alike
            var letters = Enumerable.Range(0xC0, 0x40).Concat([0xA8, 0xB8]).Select(c => Convert.ToHexString(Cell(after[i].Texture, now, c))).ToList();
            Assert.All(letters, l => Assert.Contains(l, ch => ch != '0'));
            Assert.Equal(66, letters.Distinct().Count());
        }
        // the widths: А as A, Ш wider than Г, the Latin ones as they were
        foreach (var p in patches.Where(p => p.Id.StartsWith('W')))
        {
            short Of(byte[] r, int c) => BinaryPrimitives.ReadInt16LittleEndian(r.AsSpan(c * 2));
            output.WriteLine($"{p.What}: A {Of(p.Patched, 'A')} А {Of(p.Patched, 0xC0)}, H {Of(p.Patched, 'H')} Н {Of(p.Patched, 0xCD)}, Ш {Of(p.Patched, 0xD8)}, г {Of(p.Patched, 0xE3)}, r {Of(p.Patched, 'r')}");
            Assert.InRange(Of(p.Patched, 0xC0) - Of(p.Patched, 'A'), -3, 3);
            Assert.InRange(Of(p.Patched, 0xCD) - Of(p.Patched, 'H'), -3, 3);
            // (in the smallest font a letter has eight pixels: the wide ones are squeezed into them)
            Assert.True(Of(p.Patched, 0xD8) > Of(p.Patched, 0xC3) + (p.What.EndsWith("06R", StringComparison.Ordinal) ? -1 : 1));
            Assert.All(usual, c => Assert.Equal(Of(p.Original, c), Of(p.Patched, c)));
        }
        // the picture in the package
        var font = RussianLetters.Base(game);
        Assert.NotNull(font);
        var t2 = RfiTexture.Parse(font.Data);
        Assert.True(PixelFont.FromTexture(t2).HasCyrillic);
        Assert.Equal((1024, 1024), (t2.Width, t2.Height));
    }

    [SkippableFact]
    public void A_project_gets_the_letters_when_its_texts_are_russian_and_so_does_its_mod()
    {
        var install = RealGame.Require();
        using var game = GameData.Open(install);
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("Project"), "Буквы", install);
        var items = new ItemEdits();
        items.SetTitle(1085, "Stage Sword", "Blunt Sword");
        items.Save(project);
        Assert.False(RussianLetters.Wanted(project));
        var levels = new List<BuiltLevel>();
        Assert.Empty(RussianLetters.AddTo(game, project, levels));
        Assert.Empty(levels);
        ModPackage Mod(string name) => ModPackage.Open(ModBuilder.Build(game, project.Id, new ModInfo(name), ModBuilder.Collect(game, project), t.Sub(name + ".eckmod")).File);
        var plain = ModInstaller.Plan(game, [Mod("plain")]);
        Assert.Empty(plain.Letters);

        items.SetTitle(1085, "Stage Sword", "Тупой меч");
        items.Save(project);
        Assert.True(RussianLetters.Wanted(project));
        Assert.Equal(11, RussianLetters.AddTo(game, project, levels).Count);
        Assert.Equal(RussianLetters.BaseFont, Assert.Single(levels).Target);
        var mod = Mod("russian");
        Assert.True(mod.Manifest.Russian);
        var plan = ModInstaller.Plan(game, [mod]);
        Assert.True(plan.CanInstall, string.Join("; ", plan.Problems));
        Assert.Equal(11, plan.Letters.Count);
        Assert.Contains(plan.Overrides.Single(o => o.PackageFileName == "Resource.rpk").BuildItems(game.Package("Resource.rpk")), i => i.Name == "fontbase24r.rfi");
        // a word of an ability alone is enough
        items.SetTitle(1085, "Stage Sword", null);
        items.Save(project);
        Assert.False(RussianLetters.Wanted(project));
        var a = AbilityTemplates.All.First(x => x.Key == "dash").Make();
        AbilityEdits.Save(project, a);
        Assert.True(RussianLetters.Wanted(project));
    }

    [SkippableFact]
    public void A_translated_game_is_the_same_build()
    {
        var dir = Path.Combine(RepoRoot(), "work", "rusmod", "game");
        Skip.IfNot(File.Exists(Path.Combine(dir, "Exanima.exe")), "русификатора в work/rusmod нет — тест пропущен");
        var install = GameInstall.TryOpen(dir, out var problem);
        Assert.True(install != null, problem);
        var exe = File.ReadAllBytes(install.ExePath);
        Assert.NotEqual(QuickStart.ExeSha256, install.Version.Sha256);
        Assert.True(GameCode.Is(exe) && PowerCatalog.IsKnownBuild(exe) && install.Version.IsKnown);
        // what the kit changes in the code stands in the same places
        Assert.Null(QuickStart.Check(exe));
        Assert.Null(ExePatching.Check(exe, [.. GameFixes.Patches(), .. StartPoint.AsIs(false, false), .. RuntimeModule.LoadItself]));
        Assert.NotNull(PowerCatalog.ReadCosts(exe));
        // it has its letters: nothing to add
        using var game = GameData.Open(install);
        Assert.Empty(RussianLetters.Patches(game));
        Assert.Null(RussianLetters.Problem(game));
        Assert.Null(RussianLetters.Base(game));
        // one byte of the code changed — another build
        exe[0x5000] ^= 1;
        Assert.False(PowerCatalog.IsKnownBuild(exe));
    }

    private static string RepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "EXANIMA CREATION KIT.txt")))
            d = d.Parent;
        return d?.FullName ?? AppContext.BaseDirectory;
    }
}
