using System.Globalization;
using System.Text;
using System.Text.Json;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfi;
using Eck.Core.IO;
using Eck.Core.Levels;
using Eck.Core.Powers;
using Eck.Core.Projects;

namespace Eck.Core.Abilities;

/// <summary>The project's abilities: files, checks, and what the game gets of them — the module's file, the trees of powers, the sheets of icons.</summary>
public static class AbilityEdits
{
    public const string Folder = "abilities", IconFolder = "abilities/icons";
    /// <summary>What the module of the game reads, beside the exe of the copy.</summary>
    public const string ModuleFile = "eck_abilities.txt";
    /// <summary>The icons of the moves of close combat for the game's window of skills, beside it (0.9.77): «EMV1», how many, the side of one; RGBA, rows top-down.</summary>
    public const string MovesFile = "eck_moves.bin";
    /// <summary>The side of an icon there.</summary>
    public const int MoveIcon = 128;
    /// <summary>An icon that is the picture of one of the kit's movements: «motion:kick».</summary>
    public const string MotionIcon = "motion:";
    public const int NameMax = 40, DescriptionMax = 400, TextMax = 200, MaxAbilities = 64, MaxSteps = 2048;
    private const int Cell = 512, Columns = 4;

    public static string PathOf(EckProject project, OwnAbility a) => Path.Combine(project.ScenePath(Folder), a.FileName);

    /// <summary>All abilities of the project, by domain and number; a file that does not read is left out with a problem.</summary>
    public static List<OwnAbility> Load(EckProject project, List<string>? problems = null)
    {
        var folder = project.ScenePath(Folder);
        // (a file named as the kit names them is before a copy of it somebody laid beside)
        return !Directory.Exists(folder) ? [] : Read(Directory.EnumerateFiles(folder, "*.json")
            .OrderBy(p => !PowerKey.FileDomains.Any(d => Path.GetFileName(p).StartsWith(d + "-", StringComparison.OrdinalIgnoreCase))).ThenBy(p => p, StringComparer.OrdinalIgnoreCase)
            .Select(p => ($"{Folder}/{Path.GetFileName(p)}", (Func<string>)(() => File.ReadAllText(p)))), problems);
    }

    /// <summary>Abilities of texts (files of a project, of a mod), each looked at before it is taken.</summary>
    public static List<OwnAbility> Read(IEnumerable<(string Name, Func<string> Text)> files, List<string>? problems = null)
    {
        var list = new List<OwnAbility>();
        foreach (var (name, text) in files)
        {
            try
            {
                var a = JsonSerializer.Deserialize<OwnAbility>(text(), EckJson.Options) ?? throw new InvalidDataException("пустой файл");
                if (a.Format > OwnAbility.CurrentFormat)
                    throw new InvalidDataException($"формат {a.Format} новее, чем знает комплект ({OwnAbility.CurrentFormat})");
                if (a.Nodes == null || a.Name == null || !PowerKey.FileDomains.Contains(a.Domain) || a.Number is < OwnAbility.FirstNumber or > KitMoves.LastNumber)
                    throw new InvalidDataException($"номер {a.Number} или вид не из чисел комплекта");
                if (list.Any(o => o.Domain == a.Domain && o.Number == a.Number))
                    throw new InvalidDataException($"номер {a.Number} уже есть у «{list.First(o => o.Domain == a.Domain && o.Number == a.Number).Name}»");
                list.Add(a);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException)
            {
                problems?.Add($"{name}: {ex.Message}");
            }
        }
        return list.OrderBy(a => a.Domain).ThenBy(a => a.Number).ToList();
    }

    /// <summary>Whether a key of a power is of an ability of somebody's own: a number the game has no power of.</summary>
    public static bool IsOwn(uint key) => new PowerKey(key) is { Number: >= OwnAbility.FirstNumber and <= KitMoves.LastNumber } k && PowerKey.FileDomains.Contains(k.Domain);

    /// <summary>The same ability by its key: how it binds (its kind) may have been changed since the key was written.</summary>
    public static bool Same(uint one, uint other) => (one & 0xFFFF) == (other & 0xFFFF);

    /// <summary>Whether the project has any (without reading them).</summary>
    public static bool Any(EckProject project) =>
        project.ScenePath(Folder) is var f && Directory.Exists(f) && Directory.EnumerateFiles(f, "*.json").Any();

    /// <summary>
    /// Writes an ability (the old file goes to backups). One that cannot go into the game yet is written too — it is work in progress; the
    /// game gets only those without a fatal problem.
    /// </summary>
    public static void Save(EckProject project, OwnAbility a)
    {
        var path = PathOf(project, a);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        EckJson.Backup(path, project.BackupDirectory, "ability-" + a.FileName);
        SafeFiles.WriteAllText(path, JsonSerializer.Serialize(a, EckJson.Options));
        Log.Info("abilities", $"Способность «{a.Name}» сохранена в проект «{project.Name}»: {Describe(a)}");
        project.Note($"Способность «{a.Name}»: {Describe(a)}");
    }

    public static bool Remove(EckProject project, OwnAbility a)
    {
        var path = PathOf(project, a);
        if (!File.Exists(path))
            return false;
        EckJson.Backup(path, project.BackupDirectory, "removed-ability-" + a.FileName);
        File.Delete(path);
        // its place in a tree the author has laid out goes with it
        if (PowerEdits.ProjectTree(project, a.Domain) is { } tree && tree.Nodes.FirstOrDefault(n => Same(n.Key.Value, a.Identity)) is { } node)
        {
            tree.Remove(node);
            PowerEdits.SaveTree(project, a.Domain, tree);
        }
        project.Note($"Способность «{a.Name}» убрана из проекта");
        return true;
    }

    /// <summary>Takes an ability to another tree: another number and file, the old ones go. The key the creatures know it by changes with it.</summary>
    public static void Move(EckProject project, OwnAbility a, PowerDomain domain)
    {
        if (domain == a.Domain)
            return;
        int number = NextNumber(Load(project), domain);
        var old = a.Clone();
        (a.Domain, a.Number, a.TreeX, a.TreeY) = (domain, number, null, null);
        Save(project, a);
        Remove(project, old);
    }

    /// <summary>
    /// A level whose creatures have abilities under other numbers (<paramref name="keys"/>: the old key's tree and number — the new key): for a mod whose
    /// numbers another mod has taken. The level itself when none has one of them.
    /// </summary>
    public static byte[] Rekey(byte[] level, IReadOnlyDictionary<uint, uint> keys)
    {
        var doc = new LevelDocument(new AssetPath("Resource.rpk", "level.rfc"), level);
        bool any = false;
        foreach (var c in doc.Creatures)
            if (doc.CharacterOf(c) is { } r && Ai.CreatureAi.Powers(r)?.Keys.ToList() is { } bar && bar.Any(k => keys.ContainsKey(k & 0xFFFF)))
            {
                doc.SetCharacter(c, Ai.CreatureAi.WithBar(r, bar.Select(k => keys.GetValueOrDefault(k & 0xFFFF, k)).ToList()));
                any = true;
            }
        return any ? doc.Write() : level;
    }

    /// <summary>The project's level files whose creatures have an ability: level and how many creatures.</summary>
    public static List<(string Level, int Creatures)> UsedIn(EckProject project, uint key)
    {
        var list = new List<(string, int)>();
        foreach (var entry in project.Levels)
        {
            var path = project.LevelPath(entry);
            if (!File.Exists(path))
                continue;
            try
            {
                var level = Formats.Rfc.RfcReader.Parse(File.ReadAllBytes(path));
                if (LevelCreatures.BaseChunk(level) is not { } head || CreatureBase.Parse(head) is not { } people)
                    continue;
                int n = LevelCreatures.Records(level).Count(c => c.FromLevelBase && people.Record(c.Template) is { } r && Ai.CreatureAi.Powers(r)?.Keys.Any(k => Same(k, key)) == true);
                if (n > 0)
                    list.Add((entry.Source, n));
            }
            catch (Exception ex) when (ex is IOException or EckFormatException or InvalidDataException or ArgumentException)
            {
                Log.Warn("abilities", $"{entry.File}: {ex.Message}");
            }
        }
        return list;
    }

    public static int NextNumber(IEnumerable<OwnAbility> all, PowerDomain domain)
    {
        var used = all.Where(a => a.Domain == domain).Select(a => a.Number).ToHashSet();
        return Enumerable.Range(OwnAbility.FirstNumber, OwnAbility.LastNumber - OwnAbility.FirstNumber + 1).FirstOrDefault(n => !used.Contains(n)) is > 0 and var free ? free
            : throw new InvalidOperationException($"В дереве «{PowerKey.DomainName(domain)}» больше нет места: своих способностей в одном не больше {OwnAbility.LastNumber - OwnAbility.FirstNumber + 1}");
    }

    public static string Describe(OwnAbility a) =>
        $"{KindName(a.Kind)}, фокус {AbilityBlocks.Show(a.Cost)} %, блоков {a.Nodes.Count}";

    public static string KindName(AbilityKind k) => k switch
    {
        AbilityKind.Lasting => "длительная",
        AbilityKind.Passive => "пассивная",
        _ => "мгновенная",
    };

    /// <summary>An older module does not know it: what begins when he is wounded, or slows the time (0.9.65).</summary>
    public static bool IsNewer(OwnAbility a) => a.Kind != AbilityKind.Passive && a.By == AbilityStart.Hurt || Slows(a);

    /// <summary>
    /// An installer before 0.9.77 would put it into the tree of powers, or not begin it at all: one that is learned among the moves of close combat because its author says so, that begins as only
    /// those do, whose movement has more in it than an older module knows (<paramref name="motions"/> — what the mod plays).
    /// </summary>
    public static bool IsMoveOnly(OwnAbility a, IEnumerable<Motions.LoadedMotion>? motions = null) => a.Home == AbilityHome.CloseCombat || a.BareHands == true || a.Kind != AbilityKind.Passive && a.By > AbilityStart.Hurt ||
        a.Nodes.Any(n => n.Kind == Motions.MotionEdits.GuardBlock || n.Kind == Motions.MotionEdits.Block && n.Int("mirror") != 0) ||
        motions?.Any(l => l.Motion is { More: not null } or { EndsLying: true } or { Aside: true } or { Evades: true } || l.Motion.Rate != 1 || l.Motion.StrikeFells != Motions.StrikeFells.Usual || l.Motion.StrikePower != 1) == true;

    /// <summary>It slows the time of the game.</summary>
    public static bool Slows(BlockScript s) => s.Nodes.Any(n => n.Kind == AbilityBlocks.Slow);

    /// <summary>It changes the weather or the hour over the level (0.9.69).</summary>
    public static bool ChangesSky(BlockScript s) => s.Nodes.Any(n => n.Kind is AbilityBlocks.Weather or AbilityBlocks.Hour);

    /// <summary>What is wrong with an ability, the fatal first.</summary>
    public static List<AbilityProblem> Problems(OwnAbility a)
    {
        var list = new List<AbilityProblem>();
        void Bad(string text, AbilityNode? node = null) => list.Add(new AbilityProblem(true, text, node));
        void Odd(string text, AbilityNode? node = null) => list.Add(new AbilityProblem(false, text, node));
        bool Out(float v, float min, float max) => !float.IsFinite(v) || v < min || v > max;
        if (GameText.Problem(a.Name, NameMax, lines: false) is { } name)
            Bad($"Название: {name}.");
        if (GameText.Problem(a.Description.Length == 0 ? "-" : a.Description, DescriptionMax, lines: true) is { } text)
            Bad($"Описание: {text}.");
        if (Out(a.Cost, 0, 100) || Out(a.Upkeep, 0, 100))
            Bad("Стоимость — от 0 до 100 % фокуса.");
        if (Out(a.Windup, 0, 10) || Out(a.Cooldown, 0, 3600) || Out(a.Period, 0.1f, 600) || Out(a.Creatures, 0, 3600))
            Bad("Время подготовки — до 10 с, отдыха и повтора — до часа.");
        if (AbilityBlocks.Hands.All(h => h.Motion != a.Hands))
            Bad("Такого движения рук нет.");
        if (a.Slot is < 0 or > 10 || a.Technique is < 0 or > 7)
            Bad("Ячейка панели — от 1 до 10.");
        var hands = AbilityBlocks.Hands.FirstOrDefault(h => h.Motion == a.Hands);
        if (a.Kind != AbilityKind.Passive && a.By == AbilityStart.Bar && hands.Seconds > 0 && a.Windup > hands.Seconds + 0.1f)
            Odd($"Это движение рук длится {AbilityBlocks.Show(hands.Seconds)} с: способность сработает, когда оно кончится, раньше {AbilityBlocks.Show(a.Windup)} с.");
        if (!Enum.IsDefined(a.By))
            Bad("Такого начала комплект не знает.");
        else if (a.By is not (AbilityStart.Bar or AbilityStart.AltClick or AbilityStart.AltClickUnarmed) && a.Kind == AbilityKind.Lasting)
            Bad($"«{StartName(a.By)}» — для той, что срабатывает один раз: длительную так не выключить.");
        if (!Enum.IsDefined(a.Home))
            Bad("Где её изучают, комплект не понял.");
        if (a.Kind != AbilityKind.Passive && a.By == AbilityStart.Guard && a.Node(a.Start)?.Kind != Motions.MotionEdits.GuardBlock)
            Bad("«Сама, когда бьют» — для блока «Закрыться руками»: поставьте его первым.");
        if (a.Nodes.FirstOrDefault(n => n.Kind == Motions.MotionEdits.GuardBlock) is { } guard && (a.By != AbilityStart.Guard || a.Kind == AbilityKind.Passive))
            Bad("«Закрыться руками» работает только в способности «сама, когда бьют».", guard);
        if (a.Kind != AbilityKind.Passive && a.By is AbilityStart.Prone && a.Nodes.All(n => n.Kind != Motions.MotionEdits.Block))
            Odd("Лёжа он может только перекатиться: нужен блок «Своё движение».");
        list.AddRange(BlockProblems(a, HasTarget(a), level: false));
        return list.OrderByDescending(p => p.Fatal).ToList();
    }

    /// <summary>What begins an ability, as the window says it.</summary>
    public static string StartName(AbilityStart by) => by switch
    {
        AbilityStart.AltClick => "Alt + ЛКМ",
        AbilityStart.AltClickUnarmed => "Alt + ЛКМ с пустыми руками",
        AbilityStart.Fallen => "сама, когда сбили с ног",
        AbilityStart.Hurt => "сама, когда ранят",
        AbilityStart.DoubleClick => "двойной щелчок ЛКМ",
        AbilityStart.Blow => "ЛКМ, вперемешку с обычными ударами",
        AbilityStart.AltCrouchClick => "Alt + X + ЛКМ",
        AbilityStart.Kicked => "сама, когда летит нога",
        AbilityStart.Guard => "сама, когда бьют",
        AbilityStart.Counter => "двойной щелчок ЛКМ, пока бьют",
        AbilityStart.Prone => "A или D, лёжа на животе",
        _ => "с панели сил",
    };

    /// <summary>Whether its blocks can come to a target by themselves: it is looked for, or a movement touches somebody.</summary>
    public static bool HasTarget(BlockScript a) => a.Nodes.Any(n => n.Kind == AbilityBlocks.Target || n.Kind == Motions.MotionEdits.Block && n.Other != 0);

    /// <summary>What is wrong with the blocks of an ability or of an event. <paramref name="target"/> — somebody is a target for them.</summary>
    public static List<AbilityProblem> BlockProblems(BlockScript a, bool target, bool level)
    {
        var list = new List<AbilityProblem>();
        void Bad(string text, AbilityNode? node = null) => list.Add(new AbilityProblem(true, text, node));
        void Odd(string text, AbilityNode? node = null) => list.Add(new AbilityProblem(false, text, node));
        bool Out(float v, float min, float max) => !float.IsFinite(v) || v < min || v > max;
        if (a.Nodes.Count > 200)
            Bad($"Блоков {a.Nodes.Count}, больше 200 комплект не пишет.");
        if (a.Nodes.Select(n => n.Id).Distinct().Count() != a.Nodes.Count || a.Nodes.Any(n => n.Id <= 0))
            Bad("Номера блоков повторяются.");
        if (a.Node(a.Start) == null)
            Bad(level ? "Ничего не случится: добавьте первый блок." : "Способность ничего не делает: добавьте первый блок.");
        foreach (var n in a.Nodes)
        {
            if (AbilityBlocks.Find(n.Kind) is not { } block)
            {
                Bad($"Блок «{n.Kind}» комплекту не известен.", n);
                continue;
            }
            if (block.OfLevel && !level)
            {
                Bad($"«{block.Title}» — блок событий уровня: способность не знает, в каком она уровне.", n);
                continue;
            }
            foreach (var p in block.Params.Where(p => AbilityBlocks.Asked(n, p)))
            {
                float v = n[p.Key];
                switch (p.Field)
                {
                    case AbilityField.Number when Out(v, p.Min, p.Max):
                        Bad($"«{block.Title}»: {p.Title.ToLowerInvariant()} — от {AbilityBlocks.Show(p.Min)} до {AbilityBlocks.Show(p.Max)}.", n);
                        break;
                    case AbilityField.Choice when !level && v >= p.Choices!.Count - p.ForLevel && v < p.Choices.Count:
                        Bad($"«{block.Title}»: «{p.Choices[(int)v]}» — для событий уровня: способность не знает, в каком она уровне.", n);
                        break;
                    case AbilityField.Choice when Out(v, 0, p.Choices!.Count - 1):
                        Bad($"«{block.Title}»: выбор {v} не из списка.", n);
                        break;
                    case AbilityField.Power when !float.IsFinite(v) || PowerCatalog.Find((uint)Math.Max(0, v)) == null:
                        Bad($"«{block.Title}»: такой силы в игре нет.", n);
                        break;
                    case AbilityField.Text when GameText.Problem(n.Text(p.Key), TextMax, lines: false) is { } bad:
                        Bad($"«{block.Title}»: {bad}.", n);
                        break;
                    case AbilityField.Sound when n.Text(p.Key) is var s && (s.Length is 0 or > 14 || !s.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')):
                        Bad($"«{block.Title}»: имя звука — до 14 латинских букв и цифр.", n);
                        break;
                    case AbilityField.Motion when LevelRef.Of(n.Text(p.Key)).Id == 0:
                        Bad($"«{block.Title}»: не выбрано движение. Возьмите его из файла: «Добавить из файла…».", n);
                        break;
                    case AbilityField.Creature or AbilityField.Thing or AbilityField.Driven or AbilityField.Lever or AbilityField.Object or AbilityField.Item or AbilityField.Rule when LevelRef.Of(n.Text(p.Key)).Id == 0:
                        Bad($"«{block.Title}»: не выбрано, {(p.Field == AbilityField.Creature ? "какое существо" : p.Field == AbilityField.Rule ? "какое событие" : "что")}.", n);
                        break;
                    case AbilityField.Place when LevelPlace.Of(n.Text(p.Key)) == null:
                        Bad($"«{block.Title}»: не выбрано место.", n);
                        break;
                    case AbilityField.Level when TriggerTemplates.LocaleOfLevel(n.Text(p.Key)) == null:
                        Bad($"«{block.Title}»: не выбран уровень.", n);
                        break;
                    case AbilityField.Actor when LevelActor.Like(n.Text(p.Key)) == null && LevelActor.Known.All(k => k.Name != n.Text(p.Key)):
                        Bad($"«{block.Title}»: не выбрано, кто.", n);
                        break;
                    case AbilityField.Script when n.Text(p.Key) is var s && (s.Trim().Length == 0 || s.Length > 1500 || s.Any(c => c > 0x7e)):
                        Bad(s.Trim().Length == 0 ? $"«{block.Title}»: действие не выбрано." : $"«{block.Title}»: в скрипте — только латиница, до 1500 знаков.", n);
                        break;
                }
            }
            foreach (int to in new[] { n.Next, n.Other })
                if (to != 0 && a.Node(to) == null)
                    Bad($"«{block.Title}» ведёт к блоку, которого нет.", n);
            if (block.OnWhom && n.OnTarget && !target)
                Odd(level ? $"«{block.Title}» — на цель, а цели нет: выберите её блоком «Существо уровня» или «Найти цель»." : $"«{block.Title}» — на цель, а блока «Найти цель» нет: он ничего не сделает.", n);
            if (block.Param("at") != null && n.Int("at") == 1 && !target)
                Odd($"«{block.Title}» — у цели, а цели нет: выберите её блоком {(level ? "«Существо уровня» или " : "")}«Найти цель».", n);
            if (block.Key is "dash" or "near" or "enemy" or "script" or "go" or "trade" && !target)
                Odd(level ? $"«{block.Title}» нужна цель: выберите её блоком «Существо уровня» или «Найти цель»." : $"«{block.Title}» нужна цель, а блока «Найти цель» нет.", n);
        }
        if (list.All(p => !p.Fatal))
        {
            var reached = Order(a).Select(n => n.Id).ToHashSet();
            if (a.Nodes.Count(n => !reached.Contains(n.Id)) is > 0 and var lost)
                Odd(lost == 1 ? $"До блока «{AbilityBlocks.Find(a.Nodes.First(n => !reached.Contains(n.Id)).Kind)!.Title}» дело не дойдёт: к нему ничего не ведёт."
                    : $"До {lost} блоков дело не дойдёт: к ним ничего не ведёт.", a.Nodes.First(n => !reached.Contains(n.Id)));
            if (Ring(a) is { } ring)
                Bad($"Блоки ходят по кругу без «Подождать» (круг через «{AbilityBlocks.Find(ring.Kind)!.Title}»): игра замерла бы. Вставьте паузу или «Повторить».", ring);
        }
        return list;
    }

    /// <summary>The blocks by the order the course comes to them, from 1; one it does not come to has no number.</summary>
    public static Dictionary<int, int> Numbers(BlockScript a) => Order(a).Select((n, i) => (n.Id, i)).ToDictionary(x => x.Id, x => x.i + 1);

    /// <summary>The blocks the course can come to, the first one first.</summary>
    private static List<AbilityNode> Order(BlockScript a)
    {
        var order = new List<AbilityNode>();
        var todo = new Queue<int>([a.Start]);
        while (todo.TryDequeue(out int id))
        {
            if (a.Node(id) is not { } n || order.Contains(n))
                continue;
            order.Add(n);
            todo.Enqueue(n.Next);
            if (AbilityBlocks.Find(n.Kind)?.Ways != null)
                todo.Enqueue(n.Other);
        }
        return order;
    }

    /// <summary>
    /// A block on a ring that has no pause in it («ещё раз» of «Повторить» is counted, it ends by itself; «когда дойдёт» of «Цель идёт» takes time, «не
    /// дошла» may come at once).
    /// </summary>
    private static AbilityNode? Ring(BlockScript a)
    {
        var state = new Dictionary<int, int>();
        AbilityNode? Go(int id)
        {
            if (a.Node(id) is not { } n || n.Kind == "wait" || state.GetValueOrDefault(id) == 2)
                return null;
            if (state.GetValueOrDefault(id) == 1)
                return n;
            state[id] = 1;
            var found = (n.Kind == "go" && n.Int("then") == 0 || n.Kind == Motions.MotionEdits.Block ? null : Go(n.Next)) ?? (AbilityBlocks.Find(n.Kind)?.Ways != null && n.Kind != "repeat" ? Go(n.Other) : null);
            state[id] = 2;
            return found;
        }
        return a.Nodes.Select(n => Go(n.Id)).FirstOrDefault(r => r != null);
    }

    /// <summary>Those of the project that can go into the game; the others are named in <paramref name="problems"/>.</summary>
    public static List<OwnAbility> Ready(IEnumerable<OwnAbility> all, List<string>? problems = null)
    {
        var ready = new List<OwnAbility>();
        foreach (var a in all)
        {
            if (Problems(a).FirstOrDefault(p => p.Fatal) is { } bad)
                problems?.Add($"«{a.Name}» в игру не идёт: {bad.Text}");
            else if (ready.Count == MaxAbilities)
                problems?.Add($"«{a.Name}» в игру не идёт: способностей больше {MaxAbilities}.");
            else
                ready.Add(a);
        }
        return ready;
    }

    internal static string N(float v) => v.ToString("0.######", CultureInfo.InvariantCulture);

    private static int Ms(float seconds) => (int)MathF.Round(seconds * 1000);

    /// <summary>The steps of blocks as the module reads them; <paramref name="words"/> — the last hand on the text of a step (its code and the text).</summary>
    internal static string Steps(BlockScript a, Func<int, string, string>? words = null)
    {
        var text = new StringBuilder();
        var order = Order(a);
        int At(int id) => id == 0 ? -1 : order.FindIndex(n => n.Id == id);
        foreach (var n in order)
        {
            var block = AbilityBlocks.Find(n.Kind)!;
            var s = block.Make(n);
            text.Append($"step {s.Op} who {s.Who} next {At(n.Next)} other {(block.Ways != null ? At(n.Other) : -1)} a {N(s.A)} b {N(s.B)} c {N(s.C)} d {N(s.D)} e {N(s.E)} f {N(s.F)}" +
                        (s.Text is { } t ? " text " + (words?.Invoke(s.Op, t) ?? t).Replace("\r\n", " ").Replace('\n', ' ').Replace('|', '/') : "") + "\n");
        }
        return text.ToString();
    }

    /// <summary>
    /// The module's file (src/Eck.Runtime/eck_abilities.c, «Load»): the abilities, then <paramref name="events"/> — the lines of the events of the levels
    /// (<see cref="Rules.RuleEdits.Lines"/>). <paramref name="test"/> — for the author's own test copy: a technique without a place on the bar is known there at once, though
    /// a player of the mod has to learn it.
    /// </summary>
    public static byte[] Compile(IReadOnlyList<OwnAbility> abilities, string events = "", bool test = false)
    {
        var text = new MemoryStream();
        // (each line by itself: the letters of one text do not decide how another is written)
        void Line(string s)
        {
            foreach (var one in s.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                text.Write((GameText.Encode(one + "\n") ?? Encoding.ASCII.GetBytes(one + "\n")).AsSpan());
        }
        Line("eck-abilities 1\n");
        int cell = 0;
        foreach (var a in abilities)
        {
            bool passive = a.Kind == AbilityKind.Passive, bar = a.OnBar;
            int grant = test && a.Slot == 0 && !passive && !bar ? 1 : a.Slot;
            Line($"ability {a.Identity:x} kind {(int)a.Kind} cost {N(passive ? 0 : a.Cost / 100)} windup {(bar ? Ms(a.Windup) : 0)} motion {(a.Windup > 0 && bar ? a.Hands : 0)} " +
                 $"cooldown {Ms(a.Cooldown)} upkeep {N(a.Kind == AbilityKind.Lasting ? a.Upkeep / 100 : 0)} period {Ms(a.Period)} grant {grant} creatures {(passive ? 0 : Ms(a.Creatures))}" +
                 $"{(passive || bar ? "" : $" by {(int)a.By}{(a.By == AbilityStart.Fallen && a.OnBack ? " back 1" : "")}")}{(passive || a.WithTwoHanded ? "" : " onehand 1")}" +
                 $"{(passive || !a.OnlyBareHands ? "" : " bare 1")}{(a.IsMove ? $" move {++cell}" : "")}\n");
            if (a.IsMove)
            {
                // what the game's window of skills says of it; an author's own has one text for both languages
                var kit = KitMoves.Find(a) is { } k && a.Name == k.Ability.Name && a.Description == k.Ability.Description ? k : null;
                var (key, keyEnglish) = KitMoves.Keys(a);
                string One(string s) => GameText.Normalize(s).Replace("\r\n", "|");
                Line($"name {One(a.Name)}\nabout {One(Words(a))}\nkey {key}\nkeyen {keyEnglish}\n");
                if (kit != null)
                    Line($"nameen {kit.English}\nabouten {kit.AboutEnglish}\n");
            }
            Line(Steps(a));
        }
        Line(events);
        return text.ToArray();
    }

    /// <summary>
    /// Adds to <paramref name="levels"/> what the game gets of the project's powers: its trees, and with abilities of its own — the trees and the
    /// sheets of icons that have them (in place of those already there). Called last: the project's own pictures of the sheets are in
    /// <paramref name="levels"/> by then. Returns the abilities for the module (<see cref="Compile"/>).
    /// </summary>
    public static List<OwnAbility> AddTo(GameData game, EckProject project, List<BuiltLevel> levels, List<string> problems)
    {
        var own = Load(project, problems);
        var ready = Ready(own.Concat(KitMoves.Of(project, own)), problems);
        problems.AddRange(NoPicture(project, ready));
        foreach (var b in Build(game, project, ready, levels))
        {
            levels.RemoveAll(l => l.Target.Equals(b.Target));
            levels.Add(b);
        }
        return ready;
    }

    /// <summary>Abilities whose own picture for the icon is not there: they get an icon of the game's.</summary>
    public static IEnumerable<string> NoPicture(EckProject project, IEnumerable<OwnAbility> abilities) =>
        abilities.Where(a => IconPower(a) == null && MotionOf(a) == null && Picture(project, a) == null).Select(a => $"«{a.Name}»: картинки значка {a.Icon} нет — в игре будет значок «Взрыва»");

    /// <summary>The files of the abilities beside the exe of a copy (<see cref="Playtest.PlaytestOptions.Files"/>); null — there are none.</summary>
    public static Dictionary<string, byte[]>? Files(IReadOnlyList<OwnAbility> ready, string events = "", bool test = false) =>
        ready.Count == 0 && events.Length == 0 ? null : new Dictionary<string, byte[]> { [ModuleFile] = Compile(ready, events, test) };

    /// <summary>The same with the icons of the moves among them (<see cref="MovesFile"/>), in the order the module's file has them.</summary>
    /// <param name="picture">The file of an ability's own picture, null — it has another icon.</param>
    public static Dictionary<string, byte[]>? WithIcons(Dictionary<string, byte[]>? files, GameData game, IReadOnlyList<OwnAbility> ready, Func<OwnAbility, byte[]?> picture)
    {
        var moves = ready.Where(a => a.IsMove).ToList();
        if (files == null || moves.Count == 0)
            return files;
        var w = new ByteWriter(12 + moves.Count * MoveIcon * MoveIcon * 4);
        w.U32(0x31564D45); // EMV1
        w.U32((uint)moves.Count);
        w.U32(MoveIcon);
        foreach (var a in moves)
            w.Bytes(ImageOps.Resize(Icon(game, picture(a), a), Cell, Cell, MoveIcon, MoveIcon));
        return new Dictionary<string, byte[]>(files) { [MovesFile] = w.ToArray() };
    }

    // ---------------------------------------------------------------- the trees and the icons

    /// <summary>
    /// The project's trees of powers with its abilities in them (a tree without either is the game's and not among them), and the sheets of icons
    /// that have a place for each. <paramref name="others"/> — what the project changes already: a sheet it has its own picture for is taken from there.
    /// </summary>
    public static List<BuiltLevel> Build(GameData game, EckProject project, IReadOnlyList<OwnAbility> abilities, IReadOnlyList<BuiltLevel> others)
    {
        var list = PowerEdits.BuildTrees(project);
        foreach (var b in Compose(game, abilities, p => (list.FirstOrDefault(l => l.Target.Equals(p)) ?? others.FirstOrDefault(l => l.Target.Equals(p)))?.Data, a => Picture(project, a)))
        {
            list.RemoveAll(l => l.Target.Equals(b.Target));
            list.Add(b);
        }
        return list;
    }

    /// <summary>
    /// The trees with these abilities and the sheets with their icons, made of the game's own files: for a test copy and, at a player's, for a
    /// copy with mods — so a mod carries only what its author made.
    /// </summary>
    /// <param name="changed">A file of the game as it is changed already, null — as in the game.</param>
    /// <param name="picture">The file of an ability's own picture, null — it has an icon of the game's.</param>
    public static List<BuiltLevel> Compose(GameData game, IReadOnlyList<OwnAbility> abilities, Func<AssetPath, byte[]?> changed, Func<OwnAbility, byte[]?> picture)
    {
        var list = new List<BuiltLevel>();
        // (a move of the body is learned in the window of skills: the tree of powers has magic only — 0.9.77, the user's point 76; one that stands on the bar needs its icon in the sheet all the same)
        foreach (var group in abilities.Where(a => !a.IsMove || a.OnBar).GroupBy(a => a.Domain))
        {
            var magic = group.Where(a => !a.IsMove).ToList();
            if (magic.Count > 0)
            {
                var tree = PowerTree.Parse(changed(PowerEdits.Target(group.Key)) ?? game.Read(PowerEdits.Target(group.Key)));
                foreach (var a in magic)
                    Put(tree, a);
                if (tree.Problems(group.Key).FirstOrDefault(p => p.Fatal) is { } bad)
                    throw new InvalidDataException($"{PowerEdits.RelativeTree(group.Key)}: {bad.Text}");
                list.Add(new BuiltLevel(Folder, PowerEdits.Target(group.Key), tree.Write(), tree.Nodes.Count)
                {
                    Title = $"Дерево сил «{PowerKey.DomainName(group.Key)}» и свои способности: {string.Join(", ", magic.Select(a => $"«{a.Name}»"))}",
                });
            }
            var sheet = new AssetPath("Resource.rpk", PowerKey.IconAtlas(group.Key));
            list.Add(new BuiltLevel(IconFolder, sheet, Sheet(RfiTexture.Parse(changed(sheet) ?? game.Read(sheet)), group.ToDictionary(a => a.Number, a => Icon(game, picture(a), a))), group.Count())
            {
                Title = $"Значки сил «{PowerKey.DomainName(group.Key)}» со своими",
            });
        }
        return list;
    }

    /// <summary>The ability's node in a tree: the one with its number if the author has put it there, else a new one at a free place, that needs the root.</summary>
    public static PowerNode Put(PowerTree tree, OwnAbility a)
    {
        var node = tree.Nodes.FirstOrDefault(n => Same(n.Key.Value, a.Identity));
        if (node == null)
        {
            var (x, y) = a is { TreeX: { } tx, TreeY: { } ty } ? (tx, ty) : FreePlace(tree);
            node = new PowerNode { Key = a.Key, NameIndex = tree.AddText(a.Name.Trim()), DescriptionIndex = tree.AddText(Words(a)), X = x, Y = y };
            tree.Nodes.Add(node);
            tree.Link(node, tree.Nodes[0]);
            return node;
        }
        node.Key = a.Key;
        tree.SetNodeText(node, false, a.Name.Trim());
        tree.SetNodeText(node, true, Words(a));
        return node;
    }

    /// <summary>Takes the nodes of abilities out of a tree: what needed one needs what that one did. False — there was none.</summary>
    public static bool TakeOut(PowerTree tree, IEnumerable<OwnAbility> abilities)
    {
        bool any = false;
        foreach (var a in abilities)
            while (tree.Nodes.Skip(1).FirstOrDefault(n => Same(n.Key.Value, a.Identity)) is { } node)
            {
                var needed = node.Links.Select(l => l.Target).OfType<PowerNode>().ToList();
                var children = tree.Nodes.Where(n => n.Links.Any(l => l.Target == node)).ToList();
                tree.Remove(node);
                foreach (var child in children)
                    foreach (var n in needed)
                        tree.Link(child, n);
                any = true;
            }
        return any;
    }

    private static string Words(OwnAbility a) => a.Description.Trim() is { Length: > 0 } d ? GameText.Normalize(d) : a.Name.Trim();

    /// <summary>A place in the fan over the root with nobody near (the game draws a node about 40 wide and the lines between them).</summary>
    public static (float X, float Y) FreePlace(PowerTree tree)
    {
        var root = tree.Nodes[0];
        foreach (float radius in new[] { 62f, 100, 138, 176, 214 })
            foreach (int step in new[] { 0, 1, -1, 2, -2, 3, -3, 4, -4, 5, -5, 6, -6 })
            {
                double angle = step * 15 * Math.PI / 180;
                float x = root.X + radius * (float)Math.Sin(angle), y = root.Y - radius * (float)Math.Cos(angle);
                // not under the wheel of the domains, down on the left, and not off the screen
                if (x < -108 && y > -80 || Math.Abs(x) > 190)
                    continue;
                if (tree.Nodes.All(n => (n.X - x) * (n.X - x) + (n.Y - y) * (n.Y - y) > 34 * 34))
                    return (MathF.Round(x, 2), MathF.Round(y, 2));
            }
        return (root.X, root.Y - 260);
    }

    /// <summary>
    /// A domain's sheet of icons with more of them. The game counts the columns and the rows of the sheet itself (its sides in 512s,
    /// FUN_1001d3e30) and takes the icon by the number of the power, so the sheet grows downwards.
    /// </summary>
    public static byte[] Sheet(RfiTexture game, IReadOnlyDictionary<int, byte[]> icons)
    {
        int columns = Math.Max(1, game.Width / Cell), rows = Math.Max(1, game.Height / Cell), most = Math.Max(columns * rows, icons.Keys.DefaultIfEmpty(0).Max());
        int height = (most + Columns - 1) / Columns * Cell, width = Columns * Cell;
        var sheet = new byte[width * height * 4];
        for (int i = 3; i < sheet.Length; i += 4)
            sheet[i] = 255;
        var old = RfiTexture.FlipRows(game.DecodeRgba(), game.Width, game.Height);
        void Lay(byte[] from, int fromWidth, int fx, int fy, int number)
        {
            int tx = (number - 1) % Columns * Cell, ty = (number - 1) / Columns * Cell;
            for (int y = 0; y < Cell; y++)
                Buffer.BlockCopy(from, ((fy + y) * fromWidth + fx) * 4, sheet, ((ty + y) * width + tx) * 4, Cell * 4);
        }
        for (int i = 0; i < columns * rows; i++)
            Lay(old, game.Width, i % columns * Cell, i / columns * Cell, i + 1);
        foreach (var (number, icon) in icons)
            Lay(icon, Cell, 0, 0, number);
        var header = game.Header with { Width = (uint)width, Height = (uint)height, UnpackedSize = (uint)RfiWriter.ChainSize(game.Format, width, height, game.Header.HasMips) };
        return RfiWriter.Shaped(header, sheet, width, height);
    }

    /// <summary>
    /// A domain's icons as the game will have them with these abilities among them, small: a picture (RGBA, rows top-down) of four columns of cells of
    /// <paramref name="side"/> pixels, the icon of number n in cell n − 1.
    /// </summary>
    public static (byte[] Rgba, int Columns, int Rows) SheetPicture(GameData game, EckProject? project, PowerDomain domain, IReadOnlyList<OwnAbility> own, int side)
    {
        var icons = GameIcons(game, side, domain).ToDictionary(i => new PowerKey(i.Key).Number, i => i.Rgba);
        foreach (var a in own)
            icons[a.Number] = ImageOps.Resize(Icon(game, project, a), Cell, Cell, side, side);
        int rows = (Math.Max(1, icons.Keys.DefaultIfEmpty(1).Max()) + Columns - 1) / Columns, width = Columns * side;
        var sheet = new byte[width * rows * side * 4];
        for (int i = 3; i < sheet.Length; i += 4)
            sheet[i] = 255;
        foreach (var (number, icon) in icons)
            for (int y = 0; y < side; y++)
                Buffer.BlockCopy(icon, y * side * 4, sheet, (((number - 1) / Columns * side + y) * width + (number - 1) % Columns * side) * 4, side * 4);
        return (sheet, Columns, rows);
    }

    /// <summary>The ability's icon, 512 × 512 (RGBA, rows top-down): a power's of the game, or the project's picture cut to the round of the game's icons.</summary>
    public static byte[] Icon(GameData game, EckProject? project, OwnAbility a) => Icon(game, project == null ? null : Picture(project, a), a);

    private static byte[] Icon(GameData game, byte[]? picture, OwnAbility a)
    {
        if (picture == null && MotionOf(a) is { } motion)
            picture = MotionPictures.GetOrAdd(motion, key =>
            {
                var body = Motions.MotionImport.Body(game);
                var l = Motions.MotionEdits.OfKit(key, body);
                return Motions.MotionPicture.IconPng(Motions.MotionCut.Of(l.Clip, l.Motion, body), body);
            });
        if (picture == null)
            return PowerIcon(game, new PowerKey(IconPower(a) ?? 0x201));
        var (rgba, w, h) = ImageOps.Load(picture);
        return Round(rgba, w, h);
    }

    /// <summary>(the pictures of the kit's movements are the same for everybody)</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte[]> MotionPictures = new();

    /// <summary>The kit's movement whose picture an ability has for an icon («motion:kick»); null — it has another.</summary>
    public static string? MotionOf(OwnAbility a) =>
        a.Icon.StartsWith(MotionIcon, StringComparison.Ordinal) && Motions.MotionEdits.Ready.FirstOrDefault(r => r.Key == a.Icon[MotionIcon.Length..]).Key is { } key ? key : null;

    /// <summary>The file of an ability's own picture in the project; null — it has an icon of the game's, or the file is not there.</summary>
    public static byte[]? Picture(EckProject project, OwnAbility a) =>
        IconPower(a) == null && MotionOf(a) == null && project.ScenePath(a.Icon) is var file && file.StartsWith(project.ScenePath(Folder), StringComparison.OrdinalIgnoreCase) && File.Exists(file) ? File.ReadAllBytes(file) : null;

    /// <summary>The power of the game whose icon an ability has; null — it has a picture of the project's own.</summary>
    public static uint? IconPower(OwnAbility a) =>
        a.Icon.StartsWith("power:", StringComparison.Ordinal) && uint.TryParse(a.Icon.AsSpan(6), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint id) &&
        new PowerKey(id) is { Number: > 0 } key && PowerKey.FileDomains.Contains(key.Domain) ? id : null;

    /// <summary>
    /// Every picture of the game's sheets of icons, <paramref name="side"/> pixels each: the key to give an ability (<c>power:…</c>), whose it is,
    /// the picture (RGBA, rows top-down). One of them the game has no power for (the fourteenth of the mind).
    /// </summary>
    public static List<(uint Key, string Title, byte[] Rgba)> GameIcons(GameData game, int side, PowerDomain? only = null)
    {
        var list = new List<(uint, string, byte[])>();
        foreach (var domain in PowerKey.FileDomains.Where(d => only == null || d == only))
        {
            var sheet = RfiTexture.Parse(game.Read(new AssetPath("Resource.rpk", PowerKey.IconAtlas(domain))));
            int level = 0;
            while (level + 1 < sheet.MipCount && Cell >> (level + 1) >= side)
                level++;
            int cell = Cell >> level, width = sheet.Width >> level, height = sheet.Height >> level, columns = Math.Max(1, width / cell);
            var all = RfiTexture.FlipRows(sheet.DecodeRgba(level), width, height);
            for (int number = 1; number <= columns * Math.Max(1, height / cell); number++)
            {
                int left = (number - 1) % columns * cell, top = (number - 1) / columns * cell, most = 0;
                var icon = new byte[cell * cell * 4];
                for (int y = 0; y < cell; y++)
                    Buffer.BlockCopy(all, ((top + y) * width + left) * 4, icon, y * cell * 4, cell * 4);
                for (int i = 0; i < icon.Length; i++)
                    if (i % 4 != 3)
                        most = Math.Max(most, icon[i]);
                // the places nobody has painted yet are black
                if (most < 40)
                    continue;
                var power = PowerCatalog.Of(domain).FirstOrDefault(p => p.Key.Number == number);
                list.Add((PowerKey.Make(domain, number, PowerBinding.Instant).Value, $"{PowerKey.DomainName(domain)}: {(power != null ? $"«{power.Russian}»" : "ничья")}",
                    cell == side ? icon : ImageOps.Resize(icon, cell, cell, side, side)));
            }
        }
        return list;
    }

    /// <summary>Copies a picture into the project for an ability's icon; returns what <see cref="OwnAbility.Icon"/> is to be.</summary>
    public static string TakeIcon(EckProject project, string file)
    {
        var data = File.ReadAllBytes(file);
        ImageOps.Load(data);
        var folder = project.ScenePath(IconFolder);
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, SafeFiles.SafeFileName(Path.GetFileNameWithoutExtension(file)) + Path.GetExtension(file).ToLowerInvariant());
        if (!Path.GetFullPath(file).Equals(target, StringComparison.OrdinalIgnoreCase))
            SafeFiles.WriteAllBytes(target, data);
        return project.RelativePath(target);
    }

    /// <summary>The icon of a power of the game, cut out of its domain's sheet.</summary>
    public static byte[] PowerIcon(GameData game, PowerKey key)
    {
        var sheet = RfiTexture.Parse(game.Read(new AssetPath("Resource.rpk", PowerKey.IconAtlas(key.Domain))));
        int columns = Math.Max(1, sheet.Width / Cell), rows = Math.Max(1, sheet.Height / Cell), at = Math.Clamp(key.Number - 1, 0, columns * rows - 1);
        var all = RfiTexture.FlipRows(sheet.DecodeRgba(), sheet.Width, sheet.Height);
        var icon = new byte[Cell * Cell * 4];
        for (int y = 0; y < Cell; y++)
            Buffer.BlockCopy(all, ((at / columns * Cell + y) * sheet.Width + at % columns * Cell) * 4, icon, y * Cell * 4, Cell * 4);
        return icon;
    }

    /// <summary>A picture as the game's icons are: its middle square, black outside of a circle with a soft edge.</summary>
    public static byte[] Round(byte[] rgba, int width, int height)
    {
        int side = Math.Min(width, height), left = (width - side) / 2, top = (height - side) / 2;
        var square = new byte[side * side * 4];
        for (int y = 0; y < side; y++)
            Buffer.BlockCopy(rgba, ((top + y) * width + left) * 4, square, y * side * 4, side * 4);
        var icon = side == Cell ? square : ImageOps.Resize(square, side, side, Cell, Cell);
        for (int y = 0; y < Cell; y++)
            for (int x = 0; x < Cell; x++)
            {
                float d = MathF.Sqrt((x - 255.5f) * (x - 255.5f) + (y - 255.5f) * (y - 255.5f)), k = Math.Clamp((250 - d) / 10, 0, 1) * icon[(y * Cell + x) * 4 + 3] / 255;
                int i = (y * Cell + x) * 4;
                for (int c = 0; c < 3; c++)
                    icon[i + c] = (byte)MathF.Round(icon[i + c] * k);
                icon[i + 3] = 255;
            }
        return icon;
    }
}
