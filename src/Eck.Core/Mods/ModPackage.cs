using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using Eck.Core.Formats.Rpk;
using Eck.Core.Items;
using Eck.Core.Projects;

namespace Eck.Core.Mods;

/// <summary>
/// A mod file opened for reading: its manifest and the files it holds (read into memory — a mod is small). Everything
/// in it is checked before use: names, sizes, hashes, the known change kinds; a file from the internet is data, not
/// trusted input.
/// </summary>
public sealed partial class ModPackage
{
    /// <summary>Bigger mod files are refused (a mod holds differences, not levels).</summary>
    public const long MaxFileSize = 512L << 20;
    /// <summary>Largest file inside a mod and largest entry a patch may make.</summary>
    public const long MaxEntrySize = 1L << 30;
    /// <summary>Largest picture for the icon of an ability.</summary>
    private const int MaxPicture = 32 << 20;

    private readonly Dictionary<string, byte[]> _files;

    private ModPackage(string path, ModManifest manifest, Dictionary<string, byte[]> files, string sha256, long size)
    {
        FilePath = path;
        Manifest = manifest;
        _files = files;
        Sha256 = sha256;
        Size = size;
    }

    public string FilePath { get; }
    public ModManifest Manifest { get; }
    /// <summary>SHA-256 of the whole mod file (which version of the mod a copy has).</summary>
    public string Sha256 { get; }
    public long Size { get; }

    private string? _content;

    /// <summary>
    /// What the mod does to the game, as a sum: the same for two files made of one project at different times or by different people. What it is called, who made it, when and with which kit is left out; its number and its
    /// version are not. By this the mods of those who want to play together are compared (<see cref="ModShelf.PrintOf"/>).
    /// </summary>
    public string Content
    {
        get
        {
            if (_content != null)
                return _content;
            var does = JsonSerializer.Deserialize<ModManifest>(_files[ModManifest.FileName], EckJson.Options)!;
            (does.Name, does.NameEn, does.Author, does.Description, does.KitVersion, does.BuiltUtc, does.Game) = ("", null, "", "", "", default, new ModGameInfo());
            var text = new System.Text.StringBuilder(JsonSerializer.Serialize(does, EckJson.Options));
            foreach (var (name, data) in _files.Where(f => f.Key is not (ModManifest.FileName or ModManifest.ReadmeName)).OrderBy(f => f.Key, StringComparer.Ordinal))
                text.Append('\n').Append(name).Append('\t').Append(Hashes.Sha256(data));
            return _content = Hashes.Sha256(System.Text.Encoding.UTF8.GetBytes(text.ToString()));
        }
    }

    public string Title => Manifest.Title;

    public static ModPackage Open(string path)
    {
        var full = Path.GetFullPath(path);
        var info = new FileInfo(full);
        if (!info.Exists)
            throw new FileNotFoundException($"Файла мода нет: {full}", full);
        if (info.Length > MaxFileSize)
            throw new InvalidDataException($"Файл {info.Name} слишком большой для мода ({info.Length >> 20} МБ)");
        var bytes = System.IO.File.ReadAllBytes(full);
        return Read(bytes, full);
    }

    public static ModPackage Read(byte[] bytes, string path)
    {
        var name = Path.GetFileName(path);
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        try
        {
            using var zip = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
            foreach (var e in zip.Entries)
            {
                if (e.FullName.EndsWith('/'))
                    continue;
                if (!IsSafeName(e.FullName))
                    throw new InvalidDataException($"{name}: недопустимое имя файла внутри мода «{e.FullName}»");
                files[e.FullName] = ReadCapped(e, name);
            }
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException)
        {
            throw new InvalidDataException($"{name}: это не файл мода (не открывается как архив): {ex.Message}", ex);
        }
        if (!files.TryGetValue(ModManifest.FileName, out var json))
            throw new InvalidDataException($"{name}: в файле нет {ModManifest.FileName} — это не мод комплекта");
        ModManifest manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<ModManifest>(json, EckJson.Options) ?? throw new InvalidDataException("пустой mod.json");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{name}: {ModManifest.FileName} повреждён ({ex.Message})", ex);
        }
        var package = new ModPackage(path, manifest, files, Hashes.Sha256(bytes), bytes.LongLength);
        package.Validate(name);
        return package;
    }

    /// <summary>A file of the mod (null when absent).</summary>
    public byte[]? File(string? name) => name != null && _files.TryGetValue(name, out var data) ? data : null;

    /// <summary>The mod's item changes, null when it has none.</summary>
    public ItemEdits? Items =>
        Manifest.Changes.FirstOrDefault(c => c.Kind == ModChangeKind.Items) is { } c && File(c.File) is { } json
            ? JsonSerializer.Deserialize<ItemEdits>(json, EckJson.Options)
            : null;

    /// <summary>One line per change, for people.</summary>
    public IEnumerable<string> Lines => Manifest.Lines;

    private void Validate(string name)
    {
        var m = Manifest;
        if (m.Format > ModManifest.CurrentFormat)
            throw new InvalidDataException($"{name}: мод собран более новой версией комплекта (формат {m.Format}). Обновите установщик.");
        if (string.IsNullOrWhiteSpace(m.Name))
            throw new InvalidDataException($"{name}: у мода нет названия");
        if (ModShelf.FeatureOf(m) is { } feature && !KitMods.All.Contains(feature))
            throw new InvalidDataException($"{name}: мод просит у модуля игры то, чего этот комплект не знает («{feature}»). Обновите установщик.");
        if (m.Changes.Count == 0 && m.Moves == null && m.Numbers is not { IsEmpty: false } && m.Abilities is not { Count: > 0 } && m.Rules is not { Count: > 0 } && m.Bars != true && m.Words != true && m.Hero == null && m.Body == null && m.Skies is not { Count: > 0 } && m.Trade is not { Levels.Count: > 0 } && ModShelf.FeatureOf(m) == null)
            throw new InvalidDataException($"{name}: мод ничего не меняет");
        if (m.Hero is { } hero)
        {
            try
            {
                hero.Bytes();
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException($"{name}: персонаж игрока — {ex.Message}");
            }
        }
        if (m.Abilities is { Count: > 0 } abilities)
        {
            // as if they were files of a project: known numbers and blocks, everything within its limits
            var problems = new List<string>();
            var read = Core.Abilities.AbilityEdits.Read(abilities.Select((a, i) => ($"способность {i + 1}", (Func<string>)(() => JsonSerializer.Serialize(a, EckJson.Options)))), problems);
            Core.Abilities.AbilityEdits.Ready(read, problems);
            foreach (var a in read.Where(a => Core.Abilities.AbilityEdits.IconPower(a) == null && Core.Abilities.AbilityEdits.MotionOf(a) == null))
            {
                try
                {
                    if (File(a.Icon) is not { Length: > 0 and <= MaxPicture } picture)
                        throw new InvalidDataException("картинки нет в файле мода");
                    Formats.Rfi.ImageOps.Load(picture);
                }
                catch (InvalidDataException ex)
                {
                    problems.Add($"значок «{a.Name}»: {ex.Message}");
                }
            }
            if (problems.Count > 0)
                throw new InvalidDataException($"{name}: способности мода не подходят ({problems[0]})");
        }
        if (m.Motions is { Count: > 0 } motions)
        {
            var there = new List<Motions.LoadedMotion>();
            if (motions.Count > Motions.MotionEdits.MaxMotions)
                throw new InvalidDataException($"{name}: движений мода больше {Motions.MotionEdits.MaxMotions}");
            foreach (var one in motions)
            {
                try
                {
                    var made = Motions.MotionEdits.Checked(one ?? throw new InvalidDataException("пустая запись"), File($"{Motions.MotionEdits.Folder}/{one.ClipName}") ?? throw new InvalidDataException("кадров нет в файле мода"), there);
                    if (Motions.MotionEdits.Problem(made) is { } bad)
                        throw new InvalidDataException(bad);
                    there.Add(made);
                }
                catch (InvalidDataException ex)
                {
                    throw new InvalidDataException($"{name}: движение мода «{one?.Name}» не подходит ({ex.Message})");
                }
            }
        }
        if (m.Rules is { Count: > 0 } rules)
        {
            var problems = new List<string>();
            foreach (var set in rules)
            {
                if (set?.Level == null || !Assets.AssetPath.TryParse(set.Level, out var level) || level.Inner != null || Levels.TriggerTemplates.LocaleOfLevel(level.Entry) == null)
                    problems.Add($"уровня «{set?.Level}» в игре нет");
                else if (Core.Rules.RuleEdits.Read(level.Entry, JsonSerializer.Serialize(set, EckJson.Options), problems) is { } read)
                    Core.Rules.RuleEdits.Ready(read, problems);
            }
            if (rules.Sum(s => s?.Rules?.Count ?? 0) > Core.Rules.RuleEdits.MaxRules)
                problems.Add($"событий больше {Core.Rules.RuleEdits.MaxRules}");
            if (problems.Count > 0)
                throw new InvalidDataException($"{name}: события мода не подходят ({problems[0]})");
        }
        if (m.Numbers?.Wrong() is { } wrong)
            throw new InvalidDataException($"{name}: числа мода не подходят ({wrong})");
        var required = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in m.Requires ?? [])
        {
            if (string.IsNullOrWhiteSpace(r.Id) || r.Id.Length > 200 || string.IsNullOrWhiteSpace(r.Name))
                throw new InvalidDataException($"{name}: требуемый мод без номера или названия");
            if (string.Equals(r.Id, m.Id, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"{name}: мод требует сам себя");
            if (!required.Add(r.Id))
                throw new InvalidDataException($"{name}: мод {r.Title} требуется дважды");
        }
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in m.Changes)
        {
            var what = $"{name}: изменение {c.Package}/{c.Entry}";
            if (!ModChangeKind.IsKnown(c.Kind))
                throw new InvalidDataException($"{what}: неизвестный вид «{c.Kind}» — обновите установщик");
            if (!PackageName().IsMatch(c.Package))
                throw new InvalidDataException($"{what}: недопустимое имя пакета");
            if (!RpkNames.IsValid(c.Entry, out _) || c.Entry != c.Entry.ToLowerInvariant())
                throw new InvalidDataException($"{what}: недопустимое имя записи");
            if (!keys.Add(c.Key))
                throw new InvalidDataException($"{what}: запись меняется дважды");
            // the kit's packages take new entries only, the game's — changed ones and models of own items
            bool model = c.Kind == ModChangeKind.Add && m.Format >= ModManifest.ItemsFormat && c.Package.Equals(Levels.LevelObjects.Library, StringComparison.OrdinalIgnoreCase);
            if (!model && c.Kind == ModChangeKind.Add != Assets.GameData.IsOwn(c.Package))
                throw new InvalidDataException($"{what}: своё кладётся только в пакеты комплекта");
            switch (c.Kind)
            {
                case ModChangeKind.Add:
                    if (File(c.File) is not { } added || added.Length != c.ResultSize || Hashes.Sha256(added) != c.ResultSha256)
                        throw new InvalidDataException($"{what}: файл {c.File} отсутствует или повреждён");
                    break;
                case ModChangeKind.Patch:
                    if (File(c.File) == null)
                        throw new InvalidDataException($"{what}: нет файла разницы {c.File}");
                    if (c.Made is not (null or ModChange.MadeIsland))
                        throw new InvalidDataException($"{what}: основа «{c.Made}» неизвестна — обновите установщик");
                    if (!Hashes.IsSha256(c.SourceSha256) || !Hashes.IsSha256(c.ResultSha256))
                        throw new InvalidDataException($"{what}: нет контрольных сумм");
                    if (c.ResultSize <= 0 || c.ResultSize > MaxEntrySize)
                        throw new InvalidDataException($"{what}: размер {c.ResultSize} вне допустимого");
                    break;
                case ModChangeKind.Items:
                    if (File(c.File) == null)
                        throw new InvalidDataException($"{what}: нет файла {c.File}");
                    ItemEdits? items;
                    try
                    {
                        items = Items;
                    }
                    catch (JsonException ex)
                    {
                        throw new InvalidDataException($"{what}: {c.File} повреждён ({ex.Message})", ex);
                    }
                    if (items == null || items.Format > ItemEdits.CurrentFormat)
                        throw new InvalidDataException($"{what}: {c.File} новее, чем знает установщик");
                    break;
            }
        }
    }

    private static bool IsSafeName(string name) =>
        name.Length is > 0 and < 260 && !name.StartsWith('/') && !name.Contains('\\') && !name.Contains(':') &&
        name.Split('/').All(p => p.Length > 0 && p != "." && p != "..");

    private static byte[] ReadCapped(ZipArchiveEntry e, string modName)
    {
        if (e.Length > MaxEntrySize)
            throw new InvalidDataException($"{modName}: файл {e.FullName} слишком большой");
        using var s = e.Open();
        using var ms = new MemoryStream((int)Math.Min(e.Length, 64L << 20));
        var buffer = new byte[81920];
        int n;
        while ((n = s.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (ms.Length + n > e.Length || ms.Length + n > MaxEntrySize)
                throw new InvalidDataException($"{modName}: файл {e.FullName} больше заявленного — архив повреждён");
            ms.Write(buffer, 0, n);
        }
        return ms.ToArray();
    }

    [GeneratedRegex(@"^[A-Za-z0-9_\- ]{1,64}\.rpk$")]
    private static partial Regex PackageName();
}
