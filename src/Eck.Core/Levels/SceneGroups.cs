using System.Numerics;
using System.Text.Json;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;
using Eck.Core.Projects;

namespace Eck.Core.Levels;

/// <summary>
/// The user's own groups of a level's objects (ТЗ §4.1: own groups and nesting in the scene list), as collections in
/// Blender: a group has a name, may sit inside another group and may be hidden in the view. While the level is open a
/// group holds the level's records (placements, object instances, creatures, lights) themselves; the project keeps the
/// groups in <c>levels/&lt;level&gt;.groups.json</c> with each member's kind, number in its list, name and point, so
/// they find their objects again even when objects before them were added or removed since. A record is in one group
/// at most. The game knows nothing of the groups: they are the editor's, the level file does not change.
/// </summary>
public sealed class SceneGroups
{
    /// <summary>One group: its name is unique in the level.</summary>
    public sealed class Group
    {
        internal Group(string name) => Name = name;

        public string Name { get; internal set; }
        /// <summary>The group it sits inside (null — at the top of the list).</summary>
        public Group? Parent { get; internal set; }
        /// <summary>Its objects are not drawn in the view (and are not picked there).</summary>
        public bool Hidden { get; internal set; }
        internal readonly List<object> Own = new();
        /// <summary>The records put into this group itself (not those of the groups inside it).</summary>
        public IReadOnlyList<object> Members => Own;
        /// <summary>«Оружие / Мечи».</summary>
        public string Path => Parent == null ? Name : Parent.Path + " / " + Name;
        public int Depth => Parent == null ? 0 : Parent.Depth + 1;
        /// <summary>Hidden itself or inside a hidden group.</summary>
        public bool HiddenInView => Hidden || Parent?.HiddenInView == true;

        public override string ToString() => Path;
    }

    /// <summary>Longest group name.</summary>
    public const int MaxName = 40;
    /// <summary>What a new group is called («Группа 1», «Группа 2»…).</summary>
    public const string DefaultName = "Группа";

    private readonly List<Group> _groups = new();
    private readonly Dictionary<object, Group> _of = new(ReferenceEqualityComparer.Instance);

    /// <summary>The groups in the order the list shows them: each one followed by the groups inside it.</summary>
    public IReadOnlyList<Group> All => Tree(null).ToList();
    public int Count => _groups.Count;

    /// <summary>The group a record is in, null — in none.</summary>
    public Group? GroupOf(object record) => _of.GetValueOrDefault(record);

    public Group? Find(string name) => _groups.FirstOrDefault(g => string.Equals(g.Name, name, StringComparison.CurrentCultureIgnoreCase));

    /// <summary>The groups right inside <paramref name="parent"/> (null — the top ones), in the order they were made.</summary>
    public IEnumerable<Group> Children(Group? parent) => _groups.Where(g => g.Parent == parent);

    private IEnumerable<Group> Tree(Group? parent)
    {
        foreach (var g in Children(parent))
        {
            yield return g;
            foreach (var inner in Tree(g))
                yield return inner;
        }
    }

    /// <summary>The group and all the groups inside it, at any depth.</summary>
    public IEnumerable<Group> WithInner(Group g) => Tree(g).Prepend(g);

    /// <summary>The records of the group and of all the groups inside it.</summary>
    public IEnumerable<object> MembersDeep(Group g) => WithInner(g).SelectMany(x => x.Own);

    /// <summary>The record's group (or one it sits in) is hidden in the view.</summary>
    public bool IsHidden(object record) => GroupOf(record)?.HiddenInView == true;

    /// <summary>A name as kept: spaces at the ends cut, runs of spaces made one, at most <see cref="MaxName"/> characters.</summary>
    public static string CleanName(string? name)
    {
        var s = string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return s.Length > MaxName ? s[..MaxName].TrimEnd() : s;
    }

    /// <summary>A name no group has: the wanted one, else it with a number («Группа 2»).</summary>
    public string FreeName(string? wanted = null)
    {
        var name = CleanName(wanted);
        if (name.Length == 0)
            name = DefaultName;
        if (Find(name) == null && name != DefaultName)
            return name;
        for (int n = name == DefaultName ? 1 : 2; ; n++)
        {
            var candidate = $"{name} {n}";
            if (Find(candidate) == null)
                return candidate;
        }
    }

    /// <summary>A new group (named by <see cref="FreeName"/>) with these records, taken out of their groups.</summary>
    public Group Create(string? name, IEnumerable<object> records, Group? parent = null)
    {
        if (parent != null && !_groups.Contains(parent))
            throw new ArgumentException("Такой группы в уровне нет.", nameof(parent));
        var g = new Group(FreeName(name)) { Parent = parent };
        _groups.Add(g);
        Add(g, records);
        return g;
    }

    /// <summary>Puts records into a group (out of the groups they were in); returns how many moved.</summary>
    public int Add(Group g, IEnumerable<object> records)
    {
        Known(g);
        int moved = 0;
        foreach (var r in records.Distinct(ReferenceEqualityComparer.Instance).OfType<object>().ToList())
        {
            if (_of.TryGetValue(r, out var was))
            {
                if (was == g)
                    continue;
                was.Own.Remove(r);
            }
            g.Own.Add(r);
            _of[r] = g;
            moved++;
        }
        return moved;
    }

    /// <summary>Takes records out of their groups (back to their kinds in the list); returns how many were in one.</summary>
    public int Remove(IEnumerable<object> records)
    {
        int n = 0;
        foreach (var r in records.ToList())
        {
            if (_of.Remove(r, out var g))
            {
                g.Own.Remove(r);
                n++;
            }
        }
        return n;
    }

    /// <summary>A new name; refuses an empty one and one another group has.</summary>
    public void Rename(Group g, string name)
    {
        Known(g);
        var clean = CleanName(name);
        if (clean.Length == 0)
            throw new ArgumentException("Имя группы не может быть пустым.");
        if (Find(clean) is { } other && other != g)
            throw new ArgumentException($"Группа «{clean}» уже есть в этом уровне.");
        g.Name = clean;
    }

    public void SetHidden(Group g, bool hidden)
    {
        Known(g);
        g.Hidden = hidden;
    }

    /// <summary>Puts a group inside another (null — to the top); refuses to put it inside itself or a group inside it.</summary>
    public void Nest(Group g, Group? parent)
    {
        Known(g);
        if (parent != null)
        {
            Known(parent);
            if (WithInner(g).Contains(parent))
                throw new ArgumentException($"Группу «{g.Name}» нельзя вложить в саму себя или в группу внутри неё.");
        }
        g.Parent = parent;
    }

    /// <summary>
    /// Dissolves a group: its records go to the group it sat in (or back to their kinds when it was at the top), the
    /// groups inside it move up one step. Nothing in the level is removed.
    /// </summary>
    public void Dissolve(Group g)
    {
        Known(g);
        foreach (var inner in Children(g).ToList())
            inner.Parent = g.Parent;
        var members = g.Own.ToList();
        Remove(members);
        if (g.Parent != null)
            Add(g.Parent, members);
        _groups.Remove(g);
    }

    private void Known(Group g)
    {
        if (!_groups.Contains(g))
            throw new ArgumentException($"Группы «{g.Name}» в уровне уже нет.");
    }

    // ---------------------------------------------------------------- the project's file

    /// <summary>The project-relative file of a level's groups.</summary>
    public static string FileOf(AssetPath level) => $"levels/{SafeFiles.SafeFileName(level.ToString())}.groups.json";

    private sealed class FileModel
    {
        public int Version { get; set; } = 1;
        public string Level { get; set; } = "";
        public List<GroupModel> Groups { get; set; } = new();
    }

    private sealed class GroupModel
    {
        public string Name { get; set; } = "";
        public string? Parent { get; set; }
        public bool Hidden { get; set; }
        public List<MemberModel> Members { get; set; } = new();
    }

    private sealed class MemberModel
    {
        /// <summary>placement, object, creature, light.</summary>
        public string Kind { get; set; } = "";
        public int Index { get; set; }
        /// <summary>What it is: a placement's or a light's name, a template number of an object or a creature.</summary>
        public string What { get; set; } = "";
        public float[] At { get; set; } = [];
    }

    private static string? KindOf(object record) => record switch
    {
        RfcPlacement => "placement",
        RfcObjectInstance => "object",
        RfcCreature => "creature",
        RfcNode => "light",
        _ => null,
    };

    private static string WhatOf(object record) => record switch
    {
        RfcPlacement p => p.Name.Text,
        RfcObjectInstance i => $"0x{i.Ref:X8}",
        RfcCreature c => $"0x{c.Id:X8}",
        RfcNode n => n.Name.Text,
        _ => "",
    };

    private static IEnumerable<object> RecordsOf(LevelDocument doc, string kind) => kind switch
    {
        "placement" => doc.Placements,
        "object" => doc.Instances,
        "creature" => doc.Creatures,
        "light" => doc.Lights,
        _ => [],
    };

    /// <summary>Writes the groups with the records the level has now (those removed from it are left out).</summary>
    public void Save(string path, LevelDocument doc)
    {
        var model = new FileModel { Level = doc.Source.ToString() };
        foreach (var g in All)
        {
            var gm = new GroupModel { Name = g.Name, Parent = g.Parent?.Name, Hidden = g.Hidden };
            foreach (var r in g.Own.Where(doc.Contains))
            {
                var at = LevelDocument.MatrixOf(r).Translation;
                gm.Members.Add(new MemberModel { Kind = KindOf(r)!, Index = doc.IndexOf(r), What = WhatOf(r), At = [at.X, at.Y, at.Z] });
            }
            model.Groups.Add(gm);
        }
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        EckJson.Save(path, model, null);
    }

    /// <summary>
    /// The groups of a level from the project's file (none when there is no file). A member is found at its number when
    /// the record there is the same (kind, name, point), else at the same name and point anywhere in its list; those
    /// found nowhere are counted in <paramref name="lost"/>.
    /// </summary>
    public static SceneGroups Load(string path, LevelDocument doc, out int lost)
    {
        lost = 0;
        var groups = new SceneGroups();
        if (!File.Exists(path))
            return groups;
        FileModel model;
        using (var s = File.OpenRead(path))
            model = JsonSerializer.Deserialize<FileModel>(s, EckJson.Options) ?? throw new InvalidDataException("пустой файл групп");
        var lists = new Dictionary<string, List<object>>();
        List<object> ListOf(string kind) => lists.TryGetValue(kind, out var l) ? l : lists[kind] = RecordsOf(doc, kind).ToList();
        var taken = new HashSet<object>(ReferenceEqualityComparer.Instance);
        bool Same(object r, MemberModel m)
        {
            if (taken.Contains(r) || WhatOf(r) != m.What || m.At.Length != 3)
                return false;
            var at = LevelDocument.MatrixOf(r).Translation;
            var want = new Vector3(m.At[0], m.At[1], m.At[2]);
            return Vector3.Distance(at, want) <= 1e-3f * Math.Max(1f, want.Length());
        }
        var made = new Dictionary<string, Group>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var gm in model.Groups)
        {
            var name = CleanName(gm.Name);
            if (name.Length == 0 || made.ContainsKey(name))
                name = groups.FreeName(name);
            var g = new Group(name) { Hidden = gm.Hidden };
            groups._groups.Add(g);
            made[name] = g;
            foreach (var m in gm.Members)
            {
                var list = ListOf(m.Kind);
                var at = list.FirstOrDefault(r => doc.IndexOf(r) == m.Index && Same(r, m)) ?? list.FirstOrDefault(r => Same(r, m));
                if (at == null)
                {
                    lost++;
                    continue;
                }
                taken.Add(at);
                g.Own.Add(at);
                groups._of[at] = g;
            }
        }
        // the parents after all are made; one that would close a loop (a hand-edited file) stays at the top
        for (int k = 0; k < model.Groups.Count; k++)
        {
            var g = groups._groups[k];
            if (model.Groups[k].Parent is { } p && made.TryGetValue(CleanName(p), out var parent) && parent != g)
            {
                g.Parent = parent;
                if (Loops(g))
                    g.Parent = null;
            }
        }
        return groups;

        static bool Loops(Group g)
        {
            var seen = new HashSet<Group>();
            for (var x = g; x != null; x = x.Parent)
                if (!seen.Add(x))
                    return true;
            return false;
        }
    }
}
