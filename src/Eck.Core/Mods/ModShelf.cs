using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Game;
using Eck.Core.IO;

namespace Eck.Core.Mods;

/// <summary>How a mod comes into the game of a copy.</summary>
public enum ShelfWay
{
    /// <summary>Its changes go into the packages: the copy is built anew when it is switched.</summary>
    Rebuild,
    /// <summary>It is a wish of the kit's module and nothing more: the game switches it at once.</summary>
    Module,
    /// <summary>The project that is being tried out in the kit's test copy: it cannot be switched.</summary>
    Own,
}

/// <summary>A mod a copy of the game knows.</summary>
public sealed class ShelfMod
{
    /// <summary>What the player wants.</summary>
    public bool On { get; set; }
    /// <summary>What the copy is built of now.</summary>
    public bool In { get; set; }
    public string Id { get; set; } = "";
    public string Version { get; set; } = "";
    /// <summary>What it does, as a sum (<see cref="ModPackage.Content"/>); of the kit's test copy — the number of the project.</summary>
    public string Sha256 { get; set; } = "-";
    public string Title { get; set; } = "";
    public string TitleEn { get; set; } = "";
    public string Author { get; set; } = "";
    /// <summary>Its file in the folder of the mods; «-» — it has none.</summary>
    public string File { get; set; } = "-";
    public ShelfWay Way { get; set; }
    /// <summary>The name the module knows the wish by.</summary>
    public string? Feature { get; set; }

    public string Shown => $"«{(Language.Tongue.English && TitleEn.Length > 0 ? TitleEn : Title)}»" + (string.IsNullOrWhiteSpace(Version) ? "" : " " + Version);
}

/// <summary>A copy that is about to be built anew: the game it is made of, the mods the player wants and what they do together.</summary>
public sealed record ShelfBuild(string Copy, ModCopyInfo Info, GameData Game, IReadOnlyList<ModPackage> Mods, ModPlan Plan, System.Diagnostics.Stopwatch Clock) : IDisposable
{
    public void Dispose() => Game.Dispose();
}

/// <summary>
/// The mods a copy of the game knows, on and off (the user's point 83): their files in <c>Mods</c> of the copy and a list the kit's module reads (<c>src/Eck.Runtime/eck_mods.c</c>), which turns the wishes in the
/// first menu of the game. What is wanted comes into the game when the copy is built anew (<see cref="Apply"/>): the helper does it, the mod installer copied into the same folder, while the game is closed.
/// </summary>
public sealed class ModShelf
{
    public const string Folder = "Mods", FileName = "mods.txt", NoteFile = "note.txt", HelperName = "ExanimaModInstaller.exe";
    /// <summary>The list of the kit's test copy lies beside its exe: it has no folder of mods.</summary>
    public const string TestFile = "eck_mods.txt";
    private const string Head = "eck-mods 1";

    /// <summary>Folders of a copy that is being built anew: the new files, the old ones till the new stand in their place.</summary>
    internal const string Fresh = ".eck-new", Old = ".eck-old";
    private const string Moving = ".eck-moving";

    /// <summary>The program in <see cref="Folder"/> that builds the copy anew; null — there is none.</summary>
    public string? Helper { get; set; }
    /// <summary>How long that takes, from the press to the menu of the game.</summary>
    public int Seconds { get; set; }
    /// <summary>What the copy is built of, as a number: only copies with the same one play together. 0 — no mods.</summary>
    public uint Print { get; set; }
    /// <summary>Two of the mods in it change the same (<see cref="ModPlan.Ordered"/>): in another order they are another copy.</summary>
    public bool Ordered { get; set; }
    public List<ShelfMod> Mods { get; } = [];
    /// <summary>Lines a newer kit has written: they stay as they are.</summary>
    private readonly List<string> _others = [];

    // ---------------------------------------------------------------- the file

    public static ModShelf? Read(string copy)
    {
        var path = Path.Combine(copy, Folder, FileName);
        return File.Exists(path) ? Parse(File.ReadAllText(path)) : null;
    }

    /// <summary>Null — it is not such a list, or a newer one.</summary>
    public static ModShelf? Parse(string text)
    {
        var lines = text.TrimStart('\uFEFF').Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        if (lines[0] != Head)
            return null;
        var shelf = new ModShelf();
        foreach (var line in lines.Skip(1).Where(l => l.Length > 0))
        {
            var f = line.Split('\t');
            if (f[0] == "helper" && f.Length > 1)
                shelf.Helper = f[1];
            else if (f[0] == "seconds" && f.Length > 1 && int.TryParse(f[1], NumberStyles.None, CultureInfo.InvariantCulture, out var s))
                shelf.Seconds = s;
            else if (f[0] == "print" && f.Length > 1 && uint.TryParse(f[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var p))
                shelf.Print = p;
            else if (f[0] == "ordered" && f.Length > 1)
                shelf.Ordered = f[1] == "1";
            else if (f[0] == "mod" && f.Length > 11)
                shelf.Mods.Add(new ShelfMod
                {
                    On = f[1] == "on", In = f[2] == "in", Id = f[3], Version = f[4], Sha256 = f[5], Title = f[6], TitleEn = f[7], Author = f[8], File = f[9],
                    Way = f[10] switch { "module" => ShelfWay.Module, "own" => ShelfWay.Own, _ => ShelfWay.Rebuild }, Feature = f[11] == "-" ? null : f[11],
                });
            else
                shelf._others.Add(line);
        }
        return shelf;
    }

    public string Text()
    {
        // (a tab and a line end are what holds the list together; a name longer than the window is no name)
        static string One(string? s, int most)
        {
            var clean = new string((s ?? "").Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
            return clean.Length > most ? clean[..most].TrimEnd() : clean;
        }
        var t = new StringBuilder(Head + "\n");
        if (Helper != null)
            t.Append("helper\t").Append(Helper).Append('\n');
        if (Seconds > 0)
            t.Append(CultureInfo.InvariantCulture, $"seconds\t{Seconds}\n");
        t.Append(CultureInfo.InvariantCulture, $"print\t{Print:x8}\n");
        if (Ordered)
            t.Append("ordered\t1\n");
        foreach (var l in _others)
            t.Append(l).Append('\n');
        foreach (var m in Mods)
            t.Append(string.Join('\t', "mod", m.On ? "on" : "off", m.In ? "in" : "out", One(m.Id, 60), One(m.Version, 30), One(m.Sha256, 64), One(m.Title, 70), One(m.TitleEn.Length > 0 ? m.TitleEn : m.Title, 70),
                One(m.Author, 60), m.File, m.Way.ToString().ToLowerInvariant(), m.Feature ?? "-")).Append('\n');
        return t.ToString();
    }

    public void Write(string copy)
    {
        var dir = Path.Combine(copy, Folder);
        Directory.CreateDirectory(dir);
        SafeFiles.Unmark(Path.Combine(dir, FileName));
        SafeFiles.Patiently(() => SafeFiles.WriteAllText(Path.Combine(dir, FileName), Text()));
    }

    /// <summary>The list of the kit's test copy: the project, which is there and cannot be switched; none — an empty list.</summary>
    public static byte[] OfProject(string? id, string? name, uint content)
    {
        var shelf = new ModShelf();
        if (id != null)
            shelf.Mods.Add(new ShelfMod { On = true, In = true, Id = id, Title = name ?? id, Sha256 = content.ToString("x8", CultureInfo.InvariantCulture), Way = ShelfWay.Own });
        return Encoding.UTF8.GetBytes(shelf.Text());
    }

    // ---------------------------------------------------------------- the mods

    /// <summary>A mod that is nothing but a wish of the module's, by its name there; null — it changes the game.</summary>
    public static string? FeatureOf(ModManifest m) => string.IsNullOrWhiteSpace(m.Feature) ? null : m.Feature.Trim();

    private static ShelfMod Of(ModPackage p)
    {
        var m = p.Manifest;
        var name = Path.GetFileName(p.FilePath);
        return new ShelfMod
        {
            // (a mod of the first kits has no number of its own)
            Id = m.Id.Length > 0 ? m.Id : "file:" + name, Version = m.Version, Sha256 = p.Content, Title = m.Name, TitleEn = m.NameEn ?? "", Author = m.Author, File = name,
            Way = FeatureOf(m) != null ? ShelfWay.Module : ShelfWay.Rebuild, Feature = FeatureOf(m),
        };
    }

    /// <summary>
    /// What the copy is built of, as one number: the mods with their versions and sums, whatever their order — and that too where it matters, because the later of two that change the same wins.
    /// </summary>
    public static uint PrintOf(IEnumerable<(string Id, string Version, string Sha256)> mods, bool ordered)
    {
        var list = mods.Select(m => $"{m.Id}\t{m.Version}\t{m.Sha256}".ToLowerInvariant()).ToList();
        if (list.Count == 0)
            return 0;
        var text = string.Join('\n', list.Order(StringComparer.Ordinal)) + (ordered ? "\nin this order\n" + string.Join('\n', list) : "");
        uint print = BitConverter.ToUInt32(SHA256.HashData(Encoding.UTF8.GetBytes(text)), 0);
        return print != 0 ? print : 1;
    }

    /// <summary>
    /// The copy has just been built of these: their files go onto the shelf, those that lay there before stay, switched off. <paramref name="wishes"/> — the player has chosen all of them, the kit's own too (the
    /// installer, «Сборка игры»): one of those that he has left out is off as well (0.9.79). Not in the menu of the game: only what is built into the copy is asked for there.
    /// </summary>
    internal static ModShelf Fill(string copy, ModPlan plan, string? helper, int seconds, bool wishes = true)
    {
        var dir = Path.Combine(copy, Folder);
        Directory.CreateDirectory(dir);
        var shelf = Read(copy) ?? new ModShelf();
        foreach (var m in shelf.Mods.Where(m => m.Way == ShelfWay.Rebuild || wishes && m.Way == ShelfWay.Module))
            m.On = m.In = false;
        foreach (var p in plan.Mods)
        {
            var line = shelf.Put(copy, p);
            line.On = line.In = true;
        }
        // (they stand in the order they were installed in: of two that change the same the later one wins)
        var built = plan.Mods.Select(p => shelf.Mods.First(m => m.Sha256 == p.Content)).ToList();
        var others = shelf.Mods.Where(m => !built.Contains(m)).ToList();
        shelf.Mods.Clear();
        shelf.Mods.AddRange([.. built, .. others]);
        shelf.Ordered = plan.Ordered;
        shelf.Print = PrintOf(built.Where(m => m.Way == ShelfWay.Rebuild).Select(m => (m.Id, m.Version, m.Sha256)), plan.Ordered);
        if (seconds > 0)
            shelf.Seconds = seconds;
        shelf.TakeHelper(copy, helper);
        shelf.Write(copy);
        return shelf;
    }

    /// <summary>
    /// The mod installer that lies in this kit (or is this very program), when it is one file that needs nothing beside it — a developer's build is not. Null — a copy made without it knows its mods, and
    /// they can be switched, but the game itself cannot have it built anew.
    /// </summary>
    public static string? FindHelper()
    {
        var here = AppContext.BaseDirectory;
        var places = new List<string> { Path.Combine(here, "installer", HelperName), Path.Combine(here, "..", "installer", HelperName) };
        if (Environment.ProcessPath is { } self && Same(Path.GetFileName(self), HelperName))
            places.Insert(0, self);
        return places.Select(Path.GetFullPath).FirstOrDefault(p => new FileInfo(p) is { Exists: true, Length: > 8 << 20 });
    }

    /// <summary>The program that builds the copy anew lies beside the mods: the copy needs nothing else for that.</summary>
    private void TakeHelper(string copy, string? helper)
    {
        var there = Path.Combine(copy, Folder, HelperName);
        if (helper != null && File.Exists(helper) && !string.Equals(Path.GetFullPath(helper), Path.GetFullPath(there), StringComparison.OrdinalIgnoreCase))
            try
            {
                SafeFiles.Copy(helper, there);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // (it is at work this moment: the one that is there does as well. Or a guard against viruses has not let it be written: the copy plays without it)
                Log.Warn("mod", $"Программа сборки в копии не обновлена: {ex.Message}");
            }
        Helper = File.Exists(there) ? HelperName : null;
    }

    /// <summary>The file of a mod onto the shelf; another version of one that is there takes its place, the older file stays beside it under another name.</summary>
    private ShelfMod Put(string copy, ModPackage p)
    {
        var dir = Path.Combine(copy, Folder);
        var line = Of(p);
        if (!SafeFiles.IsSameOrInside(p.FilePath, dir))
        {
            var name = Path.GetFileName(p.FilePath);
            for (int n = 2; File.Exists(Path.Combine(dir, name)) && Hashes.Sha256File(Path.Combine(dir, name)) != p.Sha256 && Mods.All(m => m.Id != line.Id || !Same(m.File, name)); n++)
                name = $"{Path.GetFileNameWithoutExtension(p.FilePath)} ({n}){ModManifest.Extension}";
            line.File = name;
            if (!File.Exists(Path.Combine(dir, name)) || Hashes.Sha256File(Path.Combine(dir, name)) != p.Sha256)
                SafeFiles.Copy(p.FilePath, Path.Combine(dir, name));
        }
        int at = Mods.FindIndex(m => Same(m.Id, line.Id));
        if (at < 0)
        {
            Mods.Add(line);
            return line;
        }
        var was = Mods[at];
        line.On = was.On;
        line.In = was.In && was.Sha256 == line.Sha256;
        if (!Same(was.File, line.File) && was.File != "-" && Path.Combine(dir, was.File) is var older && File.Exists(older))
        {
            SafeFiles.Delete(older + ".old");
            File.Move(older, older + ".old");
        }
        return Mods[at] = line;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The files the player has put into the folder of the mods come into the list, switched off; those that have gone leave it. <paramref name="refused"/> — files that are no mods, and why.
    /// </summary>
    public static ModShelf List(string copy, List<string>? refused = null)
    {
        var dir = Path.Combine(copy, Folder);
        var known = (Read(copy) ?? new ModShelf()).Mods.Select(m => m.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var found = new List<ModPackage>();
        if (Directory.Exists(dir))
            foreach (var file in Directory.EnumerateFiles(dir, "*" + ModManifest.Extension).Where(f => Same(Path.GetExtension(f), ModManifest.Extension) && !known.Contains(Path.GetFileName(f))).Order(StringComparer.OrdinalIgnoreCase))
                try
                {
                    found.Add(ModPackage.Open(file));
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    var name = Path.GetFileName(file);
                    var why = ex.Message.Contains(name, StringComparison.OrdinalIgnoreCase) ? ex.Message : $"{name}: {ex.Message}";
                    Log.Warn("mod", why);
                    refused?.Add(why);
                }
        // (the game may have turned a wish meanwhile: the list is read again, and written at once)
        var shelf = Read(copy) ?? new ModShelf();
        foreach (var p in found)
            shelf.Put(copy, p);
        int gone = shelf.Mods.RemoveAll(m => m.File != "-" && !m.In && !File.Exists(Path.Combine(dir, m.File)));
        if (found.Count > 0 || gone > 0)
            shelf.Write(copy);
        return shelf;
    }

    /// <summary>A wish turned, by the number of the mod or its name; null — there is no such mod.</summary>
    public static ShelfMod? Switch(string copy, string which, bool on)
    {
        var shelf = List(copy);
        var m = shelf.Mods.FirstOrDefault(m => Same(m.Id, which)) ?? shelf.Mods.FirstOrDefault(m => Same(m.Title, which) || Same(m.TitleEn, which) || Same(m.File, which));
        if (m == null)
            return null;
        if (m.Way == ShelfWay.Own)
            throw new InvalidOperationException($"{m.Shown} — проект, который пробуют: его не выключить");
        // (of two that change the same the later one wins: the one that is switched on last comes last)
        if (on && !m.On)
        {
            // (it stood before another that is in, and that matters: in another order it is to be built in anew)
            if (shelf.Ordered && shelf.Mods.SkipWhile(x => x != m).Skip(1).Any(x => x is { In: true, Way: ShelfWay.Rebuild }))
                m.In = false;
            shelf.Mods.Remove(m);
            shelf.Mods.Add(m);
        }
        m.On = on;
        if (m.Way == ShelfWay.Module)
            m.In = on;
        shelf.Write(copy);
        return m;
    }

    // ---------------------------------------------------------------- the copy built anew

    /// <summary>What the player wants, ready to be built: the mods, and whether they go together with his game (<see cref="ModPlan.Problems"/>). Nothing is written, the game of the copy may still run.</summary>
    public static ShelfBuild Wanted(string copy)
    {
        var dir = SafeFiles.Normalize(copy);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var info = ModInstaller.ReadCopy(dir) ?? throw new InvalidOperationException("В этой папке нет копии игры с модами");
        var mods = new List<ModPackage>();
        foreach (var m in List(dir).Mods.Where(m => m is { On: true, Way: ShelfWay.Rebuild }))
        {
            var file = Path.Combine(dir, Folder, m.File);
            mods.Add(m.File != "-" && File.Exists(file) ? ModPackage.Open(file) : throw new FileNotFoundException($"Файла мода {m.Shown} нет в папке {Folder}: выключите его или положите файл назад."));
        }
        var game = GameData.Open(GameOf(info));
        try
        {
            return new ShelfBuild(dir, info, game, mods, ModInstaller.Plan(game, mods, info.Words), clock);
        }
        catch
        {
            game.Dispose();
            throw;
        }
    }

    /// <summary>The game the copy was made of; it may have moved to another library of Steam since.</summary>
    private static GameInstall GameOf(ModCopyInfo info)
    {
        string? problem = null;
        foreach (var dir in new[] { info.GameDirectory }.Concat(Environment.GetEnvironmentVariable("ECK_GAME_DIR") is { Length: > 0 } env ? [env] : []).Concat(SteamLocator.FindGameDirectories()).Where(d => d.Length > 0))
        {
            if (GameInstall.TryOpen(dir, out var why) is { } game)
                return game;
            problem ??= why;
        }
        throw new DirectoryNotFoundException($"Сама игра не найдена: {problem ?? info.GameDirectory}. Копия собирается из её файлов.");
    }

    /// <summary>
    /// The copy built anew with the mods the player wants — and only they. It is built beside itself first and then takes the place of the old one: when anything goes wrong the copy is as it was. The saves, the settings
    /// and the mods are not touched. The game of the copy must be closed.
    /// </summary>
    public static ModInstallResult Apply(ShelfBuild wanted, IProgress<string>? progress = null)
    {
        var (dir, plan, clock) = (wanted.Copy, wanted.Plan, wanted.Clock);
        if (!plan.CanInstall)
            throw new InvalidOperationException(string.Join("\n", plan.Problems));
        Recover(dir);
        var fresh = Path.Combine(dir, Fresh);
        try
        {
            var built = ModInstaller.Install(wanted.Game, wanted.Mods, fresh, new ModInstallOptions(Progress: progress) { Plain = true, Shelf = false, Words = wanted.Info.Words, Planned = plan });
            progress?.Report("Ставлю новые файлы на место…");
            Replace(dir);
            // (the closing of the game and its way to the menu are a wait for the player too)
            var shelf = Fill(dir, plan, null, (int)Math.Ceiling(clock.Elapsed.TotalSeconds) + 6, wishes: false);
            Log.Info("mod", $"Копия {dir} собрана заново за {clock.Elapsed.TotalSeconds:0.0} с: {(plan.Mods.Count > 0 ? string.Join(", ", plan.Mods.Select(m => m.Title)) : "без модов")}, отпечаток {shelf.Print:x8}");
            return built with { Directory = dir };
        }
        finally
        {
            Drop(fresh);
        }
    }

    /// <summary>
    /// A copy that is there already built anew of these mods (<see cref="GameBuild"/>): beside itself first, as by <see cref="Apply(ShelfBuild, IProgress{string}?)"/>. What else lies on its shelf stays there,
    /// switched off.
    /// </summary>
    public static ModInstallResult Anew(GameData game, IReadOnlyList<ModPackage> mods, string copy, ModInstallOptions options)
    {
        var dir = SafeFiles.Normalize(copy);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        options.Progress?.Report("Проверяю моды…");
        var plan = options.Planned ?? ModInstaller.Plan(game, mods, options.Words);
        if (!plan.CanInstall)
            throw new InvalidOperationException(string.Join("\n", plan.Problems));
        Recover(dir);
        var fresh = Path.Combine(dir, Fresh);
        try
        {
            var built = ModInstaller.Install(game, mods, fresh, options with { Shelf = false, Planned = plan });
            options.Progress?.Report("Ставлю новые файлы на место…");
            Replace(dir);
            Fill(dir, plan, options.Helper, (int)Math.Ceiling(clock.Elapsed.TotalSeconds) + 6);
            return built with { Directory = dir };
        }
        finally
        {
            Drop(fresh);
        }
    }

    /// <inheritdoc cref="Apply(ShelfBuild, IProgress{string}?)"/>
    public static ModInstallResult Apply(string copy, IProgress<string>? progress = null)
    {
        Recover(SafeFiles.Normalize(copy));
        progress?.Report("Проверяю моды…");
        using var wanted = Wanted(copy);
        return Apply(wanted, progress);
    }

    private static List<string> TopFiles(string dir) => Directory.Exists(dir) ? Directory.EnumerateFiles(dir).ToList() : [];

    private static void Drop(string dir)
    {
        try
        {
            SafeFiles.DeleteFolder(dir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // it goes the next time
            Log.Warn("mod", $"Временная папка {dir} не убрана: {ex.Message}");
        }
    }

    /// <summary>
    /// The files of the copy go aside, those of the new one come in their place; a file cannot be moved (the game still runs, a guard against viruses reads it) — everything goes back. A word on the disk says how far it has
    /// come, for the case that the computer goes off in between.
    /// </summary>
    internal static void Replace(string dir)
    {
        var (fresh, old) = (Path.Combine(dir, Fresh), Path.Combine(dir, Old));
        var stage = Path.Combine(old, Moving);
        SafeFiles.EnsureWritable(dir);
        Drop(old);
        Directory.CreateDirectory(old);
        File.WriteAllText(stage, "out");
        var at = "";
        try
        {
            foreach (var f in TopFiles(dir))
                Move(f, Path.Combine(old, at = Path.GetFileName(f)));
            File.WriteAllText(stage, "in");
            foreach (var f in TopFiles(fresh))
                Move(f, Path.Combine(dir, at = Path.GetFileName(f)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Recover(dir);
            throw new IOException($"Файл {at} занят. Закройте программу, которая его держит (может быть, игру из этой копии), и повторите.", ex);
        }
        File.Delete(stage);
        Drop(old);
    }

    private static void Move(string from, string to)
    {
        SafeFiles.EnsureWritable(to);
        SafeFiles.Patiently(() => File.Move(from, to, overwrite: false));
    }

    /// <summary>A copy whose files were being changed when everything stopped is again what it was before.</summary>
    internal static void Recover(string dir)
    {
        var old = Path.Combine(dir, Old);
        var stage = Path.Combine(old, Moving);
        if (File.Exists(stage))
        {
            // what stands in the copy is new, as far as it has come; before that it was the rest of the old
            if (File.ReadAllText(stage) == "in")
                foreach (var f in TopFiles(dir))
                    SafeFiles.Delete(f);
            foreach (var f in TopFiles(old).Where(f => Path.GetFileName(f) != Moving))
                Move(f, Path.Combine(dir, Path.GetFileName(f)));
            File.Delete(stage);
            Log.Warn("mod", $"Копия {dir} возвращена к тому, какой была до пересборки");
        }
        Drop(old);
        Drop(Path.Combine(dir, Fresh));
    }

    // ---------------------------------------------------------------- a word for the player

    /// <summary>What the game says over its first menu when it opens the next time, once.</summary>
    public static void Note(string copy, string text)
    {
        static string Line(string s) => string.Join(' ', s.Split('\n', '\r').Select(x => x.Trim()).Where(x => x.Length > 0));
        var dir = Path.Combine(copy, Folder);
        Directory.CreateDirectory(dir);
        SafeFiles.Unmark(Path.Combine(dir, NoteFile));
        SafeFiles.WriteAllText(Path.Combine(dir, NoteFile), Line(text) + "\n" + Line(Language.Tongue.HasRussian(text) ? Language.Tongue.Kit.Translate(text) : text) + "\n");
    }
}
