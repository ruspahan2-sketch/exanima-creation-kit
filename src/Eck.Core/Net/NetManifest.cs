using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Core.Projects;

namespace Eck.Core.Net;

/// <summary>One networked thing of a level (spec §16.4): its network id, kind, what its state is and how it is synchronised.</summary>
/// <param name="NetId">(kind &lt;&lt; 24) | the index of its record (object instance or creature record) in the level.</param>
/// <param name="Source">That index.</param>
/// <param name="State">What has to be the same on every machine.</param>
/// <param name="Sync">Who owns it and how changes travel.</param>
/// <param name="Spawn">When it appears and disappears.</param>
public sealed record NetManifestEntry(uint NetId, NetKind Kind, int Source, string Name, float X, float Y, float Z, string State, string Sync, string Spawn)
{
    public string Id => $"0x{NetId:X8}";
}

/// <summary>A link of the level as a network event: what the mechanism does travels from the server as one reliable event.</summary>
public sealed record NetManifestEvent(uint From, uint To, string FromName, string ToName, string Field);

/// <summary>
/// The network description of a level (spec §16.4 «Совместимость с Creation Kit»): for every object and creature a
/// network id, a kind, the state to keep equal, the sync rule and the spawn rule; the mechanism links as network
/// events. Built from the level as it is (both ends of a session load the same level file, so ids by record index
/// agree); the game does not read it — it is the plan a network module would follow.
/// </summary>
public sealed class NetManifest
{
    public const int CurrentFormat = 1;
    public const string Folder = "net";

    public int Format { get; set; } = CurrentFormat;
    public string Level { get; set; } = "";
    public string Note { get; set; } =
        "Сетевое описание уровня (ТЗ §16.4): игра его не читает. Сетевой номер = (тип << 24) | номер записи в уровне; " +
        "у обоих игроков один и тот же файл уровня, поэтому номера совпадают. Модель — авторитетный сервер.";
    public List<NetManifestEntry> Entries { get; set; } = new();
    public List<NetManifestEvent> Events { get; set; } = new();

    public Dictionary<NetKind, int> Counts() => Entries.GroupBy(e => e.Kind).ToDictionary(g => g.Key, g => g.Count());

    /// <summary>The rules by kind: state, sync, spawn (Russian, for the user).</summary>
    public static (string State, string Sync, string Spawn) Rules(NetKind kind) => kind switch
    {
        NetKind.Creature => ("положение, поворот, скорость, движение, здоровье, цель ИИ",
                             "ИИ считает только сервер; положение 20 раз в секунду, у игроков — с интерполяцией; удар, урон, смерть — надёжные события",
                             "с уровнем; после смерти тело остаётся (физическое тело)"),
        NetKind.Door => ("заперта или нет, открыта или нет, угол створки",
                         "состояние — у сервера; открыть, закрыть, отпереть — надёжное событие от сервера; угол створки — физика сервера, 10 раз в секунду",
                         "с уровнем; не исчезает"),
        NetKind.Mechanism => ("положение (нажат, опущен), таймер",
                              "нажатие — команда игрока серверу; что сделала связь — надёжное событие от сервера",
                              "с уровнем; не исчезает"),
        NetKind.Container => ("открыт или нет, что внутри",
                              "содержимое — у сервера; взять или положить — команда серверу, результат — надёжное событие",
                              "с уровнем; не исчезает"),
        NetKind.PhysicsObject => ("положение и поворот тела (четыре частицы), скорость, у кого в руках",
                                  "в покое не шлётся; в движении — физика сервера, 10–20 раз в секунду с интерполяцией; подобрать — смена владельца (событие)",
                                  "с уровнем; подобранный исчезает из мира у всех и появляется в руках или сумке"),
        NetKind.Trigger => ("сработал или нет",
                            "проверяет сервер; срабатывание — надёжное событие (переход уровня — всем; точка сохранения — только хозяину)",
                            "с уровнем; невидим"),
        NetKind.Logic => ("внутреннее состояние логики", "только у сервера; наружу — через события связей", "с уровнем; невидим"),
        _ => ("—", "не синхронизируется (одинаков у всех из файла уровня)", "с уровнем"),
    };

    public static NetKind KindOf(LevelObjectKind k) => k switch
    {
        LevelObjectKind.Door => NetKind.Door,
        LevelObjectKind.Mechanism => NetKind.Mechanism,
        LevelObjectKind.Container => NetKind.Container,
        LevelObjectKind.Trigger => NetKind.Trigger,
        LevelObjectKind.Logic => NetKind.Logic,
        _ => NetKind.PhysicsObject,
    };

    /// <summary>The description of a level: its objects (by instance index), its creatures (by record index), its links.</summary>
    public static NetManifest Build(LevelDocument doc, LevelObjects.Globals globals)
    {
        var m = new NetManifest { Level = doc.Source.ToString() };
        var objects = LevelObjects.Read(doc.File, globals);
        foreach (var o in objects)
        {
            var kind = KindOf(o.Category);
            var (state, sync, spawn) = Rules(kind);
            var p = o.Position;
            m.Entries.Add(new NetManifestEntry(NetEntity.Id(kind, o.Index), kind, o.Index, o.Label, R(p.X), R(p.Y), R(p.Z), state, sync, spawn));
        }
        for (int k = 0; k < doc.Creatures.Count; k++)
        {
            var c = doc.Creatures[k];
            var (state, sync, spawn) = Rules(NetKind.Creature);
            string name = doc.CharacterOf(c) is { } r && CharacterRecord.IsValid(r) && CharacterRecord.Name(r) is { Length: > 0 } n ? n : $"существо {k + 1}";
            var p = c.Position;
            m.Entries.Add(new NetManifestEntry(NetEntity.Id(NetKind.Creature, k), NetKind.Creature, k, name, R(p.X), R(p.Y), R(p.Z), state, sync, spawn));
        }
        if (doc.LevelTemplates is { } templates)
        {
            foreach (var link in LevelLinks.All(templates))
            {
                var from = objects.Where(o => o.Instance.Ref == link.From).ToList();
                var to = objects.Where(o => o.Instance.Ref == link.To).ToList();
                foreach (var a in from)
                    foreach (var b in to)
                        m.Events.Add(new NetManifestEvent(NetEntity.Id(KindOf(a.Category), a.Index), NetEntity.Id(KindOf(b.Category), b.Index), a.Label, b.Label,
                                                          link.Field == LinkField.A ? "главная цель" : "вторая цель"));
            }
        }
        return m;
    }

    private static float R(float v) => MathF.Round(v, 1);

    public static string FileFor(AssetPath level) => $"{Folder}/{Path.GetFileNameWithoutExtension(level.Entry)}.json";

    /// <summary>Writes the description into the project (<c>net/&lt;level&gt;.json</c>); returns the file.</summary>
    public string Save(EckProject project, AssetPath level)
    {
        var path = project.ScenePath(FileFor(level));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Directory.CreateDirectory(project.BackupDirectory);
        EckJson.Save(path, this, project.BackupDirectory);
        Log.Info("net", $"Сетевое описание уровня {level} сохранено: {Entries.Count} объектов, {Events.Count} событий связей");
        project.Note($"Сеть: описание уровня {level} сохранено ({Entries.Count} объектов)");
        return path;
    }

    public static NetManifest Load(string path) => EckJson.Load<NetManifest>(path);

    public static string KindText(NetKind k) => k switch
    {
        NetKind.Player => "игрок",
        NetKind.Creature => "существо",
        NetKind.Door => "дверь",
        NetKind.PhysicsObject => "предмет (физика)",
        NetKind.Mechanism => "механизм",
        NetKind.Container => "хранилище",
        NetKind.Trigger => "триггер",
        NetKind.Logic => "логика",
        _ => "—",
    };
}
