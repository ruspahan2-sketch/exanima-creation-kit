using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Eck.Core.Abilities;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.IO;
using Eck.Core.Projects;

namespace Eck.Core.Motions;

/// <summary>A movement with its frames.</summary>
public sealed record LoadedMotion(OwnMotion Motion, MotionClip Clip);

/// <summary>The project's own movements: files, checks, the ones the kit brings, and what the game gets of them (<c>eck_motions.bin</c>).</summary>
public static class MotionEdits
{
    public const string Folder = "motions";
    /// <summary>What the module of the game reads, beside the exe of the copy.</summary>
    public const string ModuleFile = "eck_motions.bin";
    public const int NameMax = 40, MaxMotions = 64, MostStrikes = 4;
    /// <summary>The block that plays one, its parameter, its step for the module.</summary>
    public const string Block = "film", Param = "clip";
    public const int Op = 56;
    /// <summary>The block that holds his hands before him as a movement has them (0.9.77), its step.</summary>
    public const string GuardBlock = "guard";
    public const int GuardOp = 61;

    /// <summary>The block speaks of a movement.</summary>
    public static bool Plays(AbilityNode n) => n.Kind is Block or GuardBlock;
    private const uint ModuleMagic = 0x324F4D45; // EMO2

    /// <summary>The movements the kit brings (src/Eck.Core/Motions/Ready; seven out of open motion capture, the sweep out of numbers: research/tools/MotionMaker; the rest out of the user's own files): key, name and what is known of them.</summary>
    public static IReadOnlyList<(string Key, string Name, uint Id)> Ready { get; } =
    [
        ("kick", "Удар ногой с разворота", 0x4B49434B), ("kipup", "Подъём прыжком", 0x4B495055), ("flykick", "Удар ногой в прыжке", 0x464C594B), ("uppercut", "Связка: левой и апперкот", 0x55505043),
        ("synced", "Связка с выпадом", 0x53594E43), ("hook", "Левый по корпусу с выпадом", 0x484F4F4B), ("sweep", "Подсечка с разворотом", 0x53574550),
        ("counter", "Встречный левой", 0x434E5452), ("evade", "Уклон от ноги", 0x45564144), ("guard", "Руки у головы", 0x47415244), ("roll", "Перекат лёжа", 0x524F4C4C),
        ("backfist", "Тыльной стороной с разворота", 0x424B4653),
    ];

    /// <summary>The kit has the frames of this movement: one that was built of the open sources has ten of the twelve (Eck.Core.csproj).</summary>
    public static bool Has(string key) => typeof(MotionEdits).Assembly.GetManifestResourceInfo($"motion-{key}.emc") != null;

    /// <summary>
    /// What the kit knows of its own movements better than it finds by itself: a series of blows, a leg that flies at him in a jump, frames where he only stands (0.9.77, the user's point 76).
    /// The frames count from 1.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, Action<OwnMotion>> Known = new Dictionary<string, Action<OwnMotion>>
    {
        ["flykick"] = m =>
        {
            (m.First, m.Last, m.Rate) = (1, 34, 1.25f);
            (m.Strike, m.StrikeFrom, m.StrikeTo, m.StrikeMoment, m.StrikeFells) = (MotionBody.LeftFoot, 16, 22, 20, StrikeFells.Always);
        },
        ["backfist"] = m =>
        {
            (m.First, m.Last, m.Rate) = (7, 48, 1.25f);
            (m.Strike, m.StrikeFrom, m.StrikeTo, m.StrikeMoment, m.StrikeFells) = (MotionBody.RightHand, 24, 29, 27, StrikeFells.Reels);
        },
        ["uppercut"] = m =>
        {
            (m.First, m.Last, m.Rate) = (3, 34, 1.25f);
            (m.Strike, m.StrikeFrom, m.StrikeTo, m.StrikeMoment, m.StrikePower, m.StrikeFells) = (MotionBody.LeftHand, 6, 10, 9, 0.5f, StrikeFells.Never);
            m.More = [new MotionStrike { Bone = MotionBody.RightHand, From = 18, To = 23, Moment = 21, Fells = StrikeFells.Reels }];
        },
        ["synced"] = m =>
        {
            (m.First, m.Last, m.Rate) = (2, 35, 1.2f);
            (m.Strike, m.StrikeFrom, m.StrikeTo, m.StrikeMoment, m.StrikePower, m.StrikeFells) = (MotionBody.LeftHand, 9, 14, 12, 0.6f, StrikeFells.Never);
            m.More = [new MotionStrike { Bone = MotionBody.RightHand, From = 19, To = 24, Moment = 22, Fells = StrikeFells.Reels }];
        },
        ["hook"] = m =>
        {
            (m.First, m.Last, m.Rate) = (2, 33, 1.25f);
            (m.Strike, m.StrikeFrom, m.StrikeTo, m.StrikeMoment, m.StrikeFells) = (MotionBody.LeftHand, 17, 22, 20, StrikeFells.Reels);
        },
        ["sweep"] = m =>
        {
            (m.First, m.Last, m.Rate) = (3, 32, 1.2f);
            (m.Strike, m.StrikeFrom, m.StrikeTo, m.StrikeMoment, m.StrikeFells) = (MotionBody.RightFoot, 12, 20, 16, StrikeFells.Sweeps);
        },
        ["counter"] = m =>
        {
            (m.First, m.Last, m.Rate, m.Aside) = (2, 24, 1.3f, true);
            (m.Strike, m.StrikeFrom, m.StrikeTo, m.StrikeMoment, m.StrikeFells) = (MotionBody.LeftHand, 13, 18, 16, StrikeFells.Reels);
        },
        ["evade"] = m => (m.First, m.Last, m.Rate, m.Evades, m.Strike, m.StrikeFrom, m.StrikeTo) = (1, 25, 1.1f, true, 0, 0, 0),
        ["guard"] = m => (m.First, m.Last, m.Strike, m.StrikeFrom, m.StrikeTo) = (1, 49, 0, 0, 0),
        ["roll"] = m => (m.First, m.Last, m.Rate, m.Lies, m.EndsLying, m.Strike) = (8, 54, 1.6f, true, true, 0),
    };

    public static string PathOf(EckProject project, OwnMotion m) => Path.Combine(project.ScenePath(Folder), m.FileName);

    public static bool Any(EckProject project) => project.ScenePath(Folder) is var f && Directory.Exists(f) && Directory.EnumerateFiles(f, "*.json").Any();

    /// <summary>All movements of the project by name; one that does not read is left out with a problem.</summary>
    public static List<LoadedMotion> Load(EckProject project, List<string>? problems = null)
    {
        var folder = project.ScenePath(Folder);
        var list = new List<LoadedMotion>();
        if (!Directory.Exists(folder))
            return list;
        foreach (var path in Directory.EnumerateFiles(folder, "*.json").Order(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var m = JsonSerializer.Deserialize<OwnMotion>(File.ReadAllText(path), EckJson.Options) ?? throw new InvalidDataException("пустой файл");
                list.Add(Checked(m, File.ReadAllBytes(Path.Combine(folder, m.ClipName)), list));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
            {
                problems?.Add($"{Folder}/{Path.GetFileName(path)}: {ex.Message}");
            }
        }
        return list.OrderBy(m => m.Motion.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>A movement and the bytes of its frames, looked at before they are taken (a project may be a stranger's, a mod is).</summary>
    public static LoadedMotion Checked(OwnMotion m, byte[] data, IEnumerable<LoadedMotion> others)
    {
        if (m.Format > OwnMotion.CurrentFormat)
            throw new InvalidDataException($"формат {m.Format} новее, чем знает комплект ({OwnMotion.CurrentFormat})");
        if (m.Id == 0 || m.Name == null || others.Any(o => o.Motion.Id == m.Id))
            throw new InvalidDataException(m.Id == 0 ? "у движения нет номера" : "номер уже есть у другого движения");
        if (m.Strikes.Append(new MotionStrike { Bone = m.Strike }).FirstOrDefault(s => OwnMotion.Limbs.All(l => l.Bone != s.Bone)) is { } odd)
            throw new InvalidDataException($"кость удара {odd.Bone} — не рука и не нога");
        return new LoadedMotion(m, MotionClip.Read(data));
    }

    /// <summary>What is wrong with the numbers of a movement; null — nothing.</summary>
    public static string? Problem(LoadedMotion l)
    {
        var (m, n) = (l.Motion, l.Clip.Frames.Count);
        if (m.Name.Trim().Length == 0)
            return "у движения нет названия";
        if (m.First < 1 || m.Last > n || m.Last - m.First < 2)
            return $"кадры — от 1 до {n}, не меньше трёх";
        int before = 0;
        foreach (var s in m.Strikes)
        {
            if (s.From < m.First || s.To > m.Last || s.To < s.From || s.Moment != 0 && (s.Moment < s.From || s.Moment > s.To))
                return "кадры удара — внутри кадров движения";
            if (s.From <= before)
                return "удары идут друг за другом: следующий начинается, когда прошёл прежний";
            if (!(s.Power is >= 0 and <= 5) || !Enum.IsDefined(s.Fells))
                return "сила удара — от 0 до 500 %";
            before = s.To;
        }
        if (m.Strikes.Count > MostStrikes)
            return $"ударов в одном движении — не больше {MostStrikes}";
        if (!(m.Rate is >= 0.3f and <= 3))
            return "быстрота движения — от 30 до 300 %";
        return null;
    }

    public static void Save(EckProject project, LoadedMotion l)
    {
        var path = PathOf(project, l.Motion);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var frames = Path.Combine(Path.GetDirectoryName(path)!, l.Motion.ClipName);
        var data = l.Clip.Write();
        if (!File.Exists(frames) || !File.ReadAllBytes(frames).AsSpan().SequenceEqual(data))
        {
            EckJson.Backup(frames, project.BackupDirectory, "motion-" + l.Motion.ClipName);
            SafeFiles.WriteAllBytes(frames, data);
        }
        EckJson.Backup(path, project.BackupDirectory, "motion-" + l.Motion.FileName);
        SafeFiles.WriteAllText(path, JsonSerializer.Serialize(l.Motion, EckJson.Options));
        Log.Info("motions", $"Движение «{l.Motion.Name}» сохранено в проект «{project.Name}»: {MotionFacts.Say(l.Motion, l.Clip)}");
        project.Note($"Движение «{l.Motion.Name}»: {MotionFacts.Say(l.Motion, l.Clip)}");
    }

    public static bool Remove(EckProject project, OwnMotion m)
    {
        var path = PathOf(project, m);
        if (!File.Exists(path))
            return false;
        foreach (var file in new[] { path, Path.Combine(Path.GetDirectoryName(path)!, m.ClipName) })
            if (File.Exists(file))
            {
                EckJson.Backup(file, project.BackupDirectory, "removed-motion-" + Path.GetFileName(file));
                File.Delete(file);
            }
        project.Note($"Движение «{m.Name}» убрано из проекта");
        return true;
    }

    /// <summary>A movement of a file as a new one of the project (not saved yet): fitted, looked over, named after the file.</summary>
    public static LoadedMotion Make(SourceMotion source, string file, MotionBody body, string? name = null)
    {
        var clip = MotionFit.Fit(source, body);
        var m = new OwnMotion { Id = NewId(), Name = Named(name ?? Path.GetFileNameWithoutExtension(file)), Source = file, Action = source.Action };
        MotionFacts.Find(m, clip, body);
        return new LoadedMotion(m, clip);
    }

    /// <summary>The same movement read from its file again: the frames are new, what the author has chosen stays as far as it fits.</summary>
    public static LoadedMotion Again(LoadedMotion old, SourceMotion source, MotionBody body)
    {
        var clip = MotionFit.Fit(source, body);
        var (m, found) = (old.Motion.Clone(), old.Motion.Clone());
        MotionFacts.Find(found, old.Clip, body);
        bool own = (found.First, found.Last, found.Strike, found.StrikeFrom, found.StrikeTo, found.Lies) != (m.First, m.Last, m.Strike, m.StrikeFrom, m.StrikeTo, m.Lies);
        if (!own || Problem(new LoadedMotion(m, clip)) != null)
            MotionFacts.Find(m, clip, body);
        return new LoadedMotion(m, clip);
    }

    private static string Named(string name)
    {
        name = Regex.Replace(name.Replace('_', ' '), @"\s+", " ").Trim();
        return name.Length == 0 ? "Движение" : name.Length > NameMax ? name[..NameMax].Trim() : name;
    }

    private static uint NewId()
    {
        // (a number of the kit's own movements is never taken)
        uint id;
        do
            id = BinaryPrimitives.ReadUInt32LittleEndian(RandomNumberGenerator.GetBytes(4)) | 0x80000000;
        while (id == uint.MaxValue);
        return id;
    }

    /// <summary>One of the kit's movements (<see cref="Ready"/>).</summary>
    public static LoadedMotion OfKit(string key, MotionBody body)
    {
        var (_, name, id) = Ready.First(r => r.Key == key);
        using var s = typeof(MotionEdits).Assembly.GetManifestResourceStream($"motion-{key}.emc") ?? throw new InvalidDataException($"движения «{key}» в комплекте нет");
        var data = new byte[s.Length];
        s.ReadExactly(data);
        var clip = MotionClip.Read(data);
        var m = new OwnMotion { Id = id, Name = name, Source = "комплект" };
        MotionFacts.Find(m, clip, body);
        if (Known.TryGetValue(key, out var set))
            set(m);
        return new LoadedMotion(m, clip);
    }

    /// <summary>
    /// Makes ready what an ability of a template needs in the project: the kit's movement and a picture of it for the icon. <paramref name="say"/> — the kit's name of the movement
    /// in the language of the interface.
    /// </summary>
    public static void Prepare(EckProject project, OwnAbility a, string key, MotionBody body, Func<string, string>? say = null)
    {
        uint id = Ready.First(r => r.Key == key).Id;
        if (Load(project).All(l => l.Motion.Id != id))
        {
            var made = OfKit(key, body);
            made.Motion.Name = say?.Invoke(made.Motion.Name) ?? made.Motion.Name;
            Save(project, made);
        }
        Dress(project, a, Load(project).First(l => l.Motion.Id == id), body);
    }

    /// <summary>The blocks of an ability that play a movement call it by its name in the project, and the ability has its picture for an icon.</summary>
    public static void Dress(EckProject project, OwnAbility a, LoadedMotion l, MotionBody body)
    {
        foreach (var n in a.Nodes.Where(n => Plays(n) && LevelRef.Of(n.Text(Param)).Id is var id && (id == 0 || id == l.Motion.Id)))
            n.SetText(Param, new LevelRef(l.Motion.Id, l.Motion.Name).ToString());
        a.Icon = TakePicture(project, l, body);
    }

    /// <summary>The picture of a movement among the icons of the project; its place in it.</summary>
    public static string TakePicture(EckProject project, LoadedMotion l, MotionBody body)
    {
        var file = Path.Combine(project.ScenePath(AbilityEdits.IconFolder), $"motion-{l.Motion.Id:x8}.png");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        SafeFiles.WriteAllBytes(file, MotionPicture.IconPng(MotionCut.Of(l.Clip, l.Motion, body), body));
        return project.RelativePath(file);
    }

    // ---------------------------------------------------------------- who plays them

    /// <summary>The movements the blocks of abilities and events play.</summary>
    public static HashSet<uint> UsedBy(IEnumerable<BlockScript> scripts) =>
        scripts.SelectMany(s => s.Nodes).Where(Plays).Select(n => LevelRef.Of(n.Text(Param)).Id).Where(id => id != 0).ToHashSet();

    /// <summary>The same by the module's file of abilities and events, as it is compiled.</summary>
    internal static HashSet<uint> UsedBy(byte[] compiled) => Played(compiled).Select(p => p.Id).ToHashSet();

    /// <summary>What the steps of the module's file play, and which way: as it is, left for right.</summary>
    private static HashSet<(uint Id, bool Mirrored)> Played(byte[] compiled)
    {
        var played = new HashSet<(uint, bool)>();
        foreach (Match m in Regex.Matches(Encoding.Latin1.GetString(compiled), $@"^step ({Op}|{GuardOp}) .* a (\d+) b (\d+) c \S+ d (\S+) ", RegexOptions.Multiline))
        {
            uint id = uint.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) | uint.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) << 16;
            // (0 — as it is, 1 — mirrored, 2 — by the key he presses: both)
            int way = m.Groups[1].Value == $"{Op}" ? (int)float.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) : 0;
            if (way != 1)
                played.Add((id, false));
            if (way != 0)
                played.Add((id, true));
        }
        return played;
    }

    /// <summary>Movements that go under other numbers now (<paramref name="moved"/>: the old and the new): the blocks follow.</summary>
    public static void Renumber(BlockScript script, IReadOnlyDictionary<uint, uint> moved)
    {
        foreach (var n in script.Nodes.Where(Plays))
            if (LevelRef.Of(n.Text(Param)) is var r && moved.TryGetValue(r.Id, out uint id))
                n.SetText(Param, (r with { Id = id }).ToString());
    }

    /// <summary>The abilities and the events of the project that play a movement, by their names.</summary>
    public static List<string> Users(EckProject project, uint id)
    {
        bool Uses(BlockScript s) => s.Nodes.Any(n => Plays(n) && LevelRef.Of(n.Text(Param)).Id == id);
        return [.. AbilityEdits.Load(project).Where(Uses).Select(a => $"«{a.Name}»"), .. Rules.RuleEdits.LoadAll(project).SelectMany(s => s.Rules).Where(Uses).Select(r => $"событие «{r.Name}»")];
    }

    /// <summary>The blocks that play a movement call it as it is called now; how many abilities and levels with events were written for it.</summary>
    public static int Named(EckProject project, OwnMotion m)
    {
        bool Call(BlockScript s)
        {
            bool any = false;
            foreach (var n in s.Nodes.Where(n => Plays(n) && LevelRef.Of(n.Text(Param)) is var r && r.Id == m.Id && r.Name != m.Name))
            {
                n.SetText(Param, new LevelRef(m.Id, m.Name).ToString());
                any = true;
            }
            return any;
        }
        int written = 0;
        foreach (var a in AbilityEdits.Load(project).Where(Call))
        {
            AbilityEdits.Save(project, a);
            written++;
        }
        foreach (var set in Rules.RuleEdits.LoadAll(project).Where(s => s.Rules.Count(Call) > 0))
        {
            Rules.RuleEdits.Save(project, set);
            written++;
        }
        return written;
    }

    /// <summary>What the blocks play and neither the project nor the kit has.</summary>
    public static IEnumerable<string> Missing(IEnumerable<BlockScript> scripts, IReadOnlyCollection<uint> there) =>
        scripts.SelectMany(s => s.Nodes).Where(Plays).Select(n => LevelRef.Of(n.Text(Param))).Where(r => r.Id != 0 && !IsKits(r.Id) && !there.Contains(r.Id)).Select(r => $"движения «{r.Name}» в проекте нет").Distinct();

    // ---------------------------------------------------------------- for the game

    /// <summary>The files of a copy with the movements its abilities and events play.</summary>
    public static Dictionary<string, byte[]>? With(Dictionary<string, byte[]>? files, GameData game, EckProject? project, List<string>? problems = null)
    {
        if (files == null || project == null || !files.TryGetValue(AbilityEdits.ModuleFile, out var compiled) || UsedBy(compiled) is not { Count: > 0 } used)
            return files;
        return With(files, game, WithKit(Load(project, problems), used, MotionImport.Body(game)), used, problems);
    }

    /// <summary>These movements and those of the kit among <paramref name="used"/> that are not there: the kit's own moves (<see cref="KitMoves"/>) play them without a file in the project.</summary>
    public static List<LoadedMotion> WithKit(IReadOnlyList<LoadedMotion> all, IReadOnlySet<uint> used, MotionBody body) =>
        [.. all, .. Ready.Where(r => used.Contains(r.Id) && all.All(l => l.Motion.Id != r.Id)).Select(r => OfKit(r.Key, body))];

    /// <summary>The movement is the kit's own: always there.</summary>
    public static bool IsKits(uint id) => Ready.Any(r => r.Id == id);

    public static Dictionary<string, byte[]> With(Dictionary<string, byte[]> files, GameData game, IReadOnlyList<LoadedMotion> all, IReadOnlySet<uint> used, List<string>? problems = null)
    {
        var ready = new List<LoadedMotion>();
        foreach (var l in all.Where(l => used.Contains(l.Motion.Id)))
        {
            if (Problem(l) is { } bad)
                problems?.Add($"движение «{l.Motion.Name}» в игру не идёт: {bad}");
            else if (ready.Count == MaxMotions)
                problems?.Add($"движение «{l.Motion.Name}» в игру не идёт: их больше {MaxMotions}");
            else
                ready.Add(l);
        }
        if (used.Count(u => all.All(l => l.Motion.Id != u)) is > 0 and var lost)
            problems?.Add($"движений, которые играют блоки, в проекте нет: {lost}");
        var mirrored = files.TryGetValue(AbilityEdits.ModuleFile, out var compiled) ? Played(compiled).Where(p => p.Mirrored).Select(p => p.Id).ToHashSet() : [];
        return ready.Count == 0 ? files : new Dictionary<string, byte[]>(files) { [ModuleFile] = Compile(ready, MotionImport.Body(game), mirrored) };
    }

    /// <summary>The module's file (src/Eck.Runtime/eck_motions.c, «Load»). <paramref name="mirrored"/> — those that are played left for right too: they go in once more.</summary>
    public static byte[] Compile(IReadOnlyList<LoadedMotion> motions, MotionBody body, IReadOnlySet<uint>? mirrored = null)
    {
        var all = motions.SelectMany(l => mirrored?.Contains(l.Motion.Id) == true ? new[] { (l, false), (l, true) } : [(l, false)]).ToList();
        var w = new ByteWriter(64 + all.Sum(m => m.l.Clip.Frames.Count * 300));
        w.U32(ModuleMagic);
        w.U32((uint)all.Count);
        foreach (var (l, turned) in all)
        {
            var (cut, m) = (MotionCut.Of(l.Clip, l.Motion, body, turned), l.Motion);
            w.U32(m.Id);
            w.U32((uint)cut.Frames.Count);
            w.U32(MotionClip.Bones);
            w.U32((cut.Lies ? 1u : 0) | (m.EndsLying ? 2u : 0) | (m.Aside ? 4u : 0) | (m.Evades ? 8u : 0) | (turned ? 16u : 0));
            w.U32((uint)cut.Strikes.Count);
            foreach (float v in new[] { cut.Fps, body.Leg, cut.Turn })
                w.F32(v);
            foreach (var s in cut.Strikes)
            {
                w.U32((uint)s.Bone);
                w.U32((uint)s.From);
                w.U32((uint)s.To);
                w.U32((uint)s.Fells);
                foreach (float v in new[] { s.Moment, s.Reach, s.High, s.Power })
                    w.F32(v);
            }
            var data = new byte[MotionClip.SizeOf(1)];
            foreach (var f in cut.Frames)
            {
                MotionClip.WriteFrame(data, f);
                w.Bytes(data);
            }
        }
        return w.ToArray();
    }
}
