using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Levels;
using Eck.Core.Projects;

namespace Eck.Core.Physics;

/// <summary>A changed body of a model: by its number among the model's bodies (<see cref="Node"/> helps reading and checks).</summary>
public sealed class PhysicsBodyEdit
{
    public int Body { get; set; }
    public string? Node { get; set; }
    /// <summary>Mass, kg; null — the game's.</summary>
    public float? Mass { get; set; }
    /// <summary>The particles' four factors (moves the centre of mass); null — the game's.</summary>
    public float[]? Factors { get; set; }
    /// <summary>Changed links; null — all as in the game.</summary>
    public List<PhysicsLinkEdit>? Links { get; set; }
}

/// <summary>A changed link of a body: by its number; null fields — the game's.</summary>
public sealed class PhysicsLinkEdit
{
    public int Link { get; set; }
    /// <summary>A rope's length, cm.</summary>
    public float? Length { get; set; }
    public float? Strength { get; set; }
    public float? Softness { get; set; }

    public bool Same(PhysicsLinkEdit other) =>
        Link == other.Link && Length == other.Length && Strength == other.Strength && Softness == other.Softness;
}

/// <summary>A changed physical material code of a surface material stored in the model.</summary>
public sealed class PhysicsMaterialEdit
{
    public int Material { get; set; }
    public string? Name { get; set; }
    public string Code { get; set; } = "";
}

/// <summary>The project's changes of one model file.</summary>
public sealed class PhysicsModelEdit
{
    public string Package { get; set; } = "";
    public string Entry { get; set; } = "";
    public List<PhysicsBodyEdit> Bodies { get; set; } = new();
    public List<PhysicsMaterialEdit> Materials { get; set; } = new();

    public AssetPath Path => new(Package, Entry);
    public bool IsEmpty => Bodies.Count == 0 && Materials.Count == 0;
}

/// <summary>The project's physics changes (<c>physics/edits.json</c>).</summary>
public sealed class PhysicsEditSet
{
    public const int CurrentFormat = 1;
    public int Format { get; set; } = CurrentFormat;
    public List<PhysicsModelEdit> Models { get; set; } = new();

    public PhysicsModelEdit? Find(AssetPath path) =>
        Models.FirstOrDefault(m => string.Equals(m.Package, path.Package, StringComparison.OrdinalIgnoreCase) &&
                                   string.Equals(m.Entry, path.Entry, StringComparison.OrdinalIgnoreCase));

    private PhysicsModelEdit Get(AssetPath path)
    {
        if (Find(path) is { } m)
            return m;
        m = new PhysicsModelEdit { Package = path.Package, Entry = path.Entry };
        Models.Add(m);
        Models.Sort((a, b) => string.Compare(a.Path.ToString(), b.Path.ToString(), StringComparison.OrdinalIgnoreCase));
        return m;
    }

    private void DropEmpty(AssetPath path)
    {
        if (Find(path) is { IsEmpty: true } m)
            Models.Remove(m);
    }

    /// <summary>
    /// Stores a body's state against the game's: mass and factors equal to the game's are not stored. True when the
    /// set changed.
    /// </summary>
    public bool SetBody(AssetPath path, PhysicsPart part, PhysicsBody body)
    {
        var model = Get(path);
        var old = model.Bodies.FirstOrDefault(b => b.Body == part.Index);
        float? mass = body.InverseMass == body.OriginalInverseMass ? null : body.Mass;
        float[]? factors = Enumerable.Range(0, 4).All(i => body.Factors[i] == body.OriginalFactor(i)) ? null : body.Factors.ToArray();
        var links = LinksOf(body);
        bool changed;
        if (mass == null && factors == null && links == null)
        {
            changed = old != null && model.Bodies.Remove(old);
        }
        else
        {
            changed = old == null || old.Mass != mass || !SameFactors(old.Factors, factors) || !SameLinks(old.Links, links);
            old ??= Add(model, part);
            old.Mass = mass;
            old.Factors = factors;
            old.Links = links;
        }
        DropEmpty(path);
        return changed;
    }

    /// <summary>Stores a material's code (the game's — the change is dropped). True when the set changed.</summary>
    public bool SetCode(AssetPath path, PhysicsMaterialSlot slot, string code)
    {
        PhysicsMaterials.Bytes(code); // throws for a bad code
        var model = Get(path);
        var old = model.Materials.FirstOrDefault(m => m.Material == slot.Index);
        bool changed;
        if (code == slot.Code)
        {
            changed = old != null && model.Materials.Remove(old);
        }
        else
        {
            changed = old == null || old.Code != code;
            if (old == null)
            {
                old = new PhysicsMaterialEdit { Material = slot.Index, Name = slot.Name };
                model.Materials.Add(old);
                model.Materials.Sort((a, b) => a.Material.CompareTo(b.Material));
            }
            old.Code = code;
        }
        DropEmpty(path);
        return changed;
    }

    /// <summary>Drops every change of a model. True when there were some.</summary>
    public bool Reset(AssetPath path) => Find(path) is { } m && Models.Remove(m);

    private static PhysicsBodyEdit Add(PhysicsModelEdit model, PhysicsPart part)
    {
        var e = new PhysicsBodyEdit { Body = part.Index, Node = part.NodeName };
        model.Bodies.Add(e);
        model.Bodies.Sort((a, b) => a.Body.CompareTo(b.Body));
        return e;
    }

    private static bool SameFactors(float[]? a, float[]? b) =>
        a == null ? b == null : b != null && a.AsSpan().SequenceEqual(b);

    /// <summary>A body's links against the game's: only the changed numbers; null — none changed.</summary>
    private static List<PhysicsLinkEdit>? LinksOf(PhysicsBody body)
    {
        var list = new List<PhysicsLinkEdit>();
        for (int i = 0; i < body.Links.Count; i++)
        {
            var now = body.Links[i];
            var game = body.OriginalLink(i);
            if (now == game)
                continue;
            list.Add(new PhysicsLinkEdit
            {
                Link = i,
                Length = now.MaxDistance != game.MaxDistance ? now.MaxDistance : null,
                Strength = now.Strength != game.Strength ? now.Strength : null,
                Softness = now.Softness != game.Softness ? now.Softness : null,
            });
        }
        return list.Count > 0 ? list : null;
    }

    private static bool SameLinks(List<PhysicsLinkEdit>? a, List<PhysicsLinkEdit>? b) =>
        a == null || a.Count == 0 ? b == null || b.Count == 0 : b != null && a.Count == b.Count && a.Zip(b).All(p => p.First.Same(p.Second));
}

/// <summary>
/// The project's changes of the physics of game models (mass, centre of mass, links, physical material codes): kept in
/// <c>physics/edits.json</c> against the game's files and turned into patched copies of those files for a test copy or
/// a mod (only the changed bytes differ). The game's files are never touched.
/// </summary>
public static class PhysicsEdits
{
    public const string File = "physics/edits.json";

    public static PhysicsEditSet Load(EckProject project)
    {
        var path = project.ScenePath(File);
        if (!System.IO.File.Exists(path))
            return new PhysicsEditSet();
        var set = EckJson.Load<PhysicsEditSet>(path);
        if (set.Format > PhysicsEditSet.CurrentFormat)
            throw new InvalidDataException($"{File}: формат {set.Format} новее, чем знает комплект ({PhysicsEditSet.CurrentFormat})");
        return set;
    }

    /// <summary>Writes the set (the previous file goes to <c>backups/</c>); an empty set removes the file (kept as a backup).</summary>
    public static void Save(EckProject project, PhysicsEditSet set)
    {
        var path = project.ScenePath(File);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        Directory.CreateDirectory(project.BackupDirectory);
        set.Models.RemoveAll(m => m.IsEmpty);
        if (set.Models.Count == 0)
        {
            if (System.IO.File.Exists(path))
            {
                EckJson.Save(path, set, project.BackupDirectory);
                System.IO.File.Delete(path);
            }
            return;
        }
        EckJson.Save(path, set, project.BackupDirectory);
        Log.Info("physics", $"Физика сохранена в проект «{project.Name}»: изменено моделей {set.Models.Count}");
        project.Note($"Физика: сохранены правки {set.Models.Count} моделей");
    }

    /// <summary>
    /// A model as the project changes it: the game's file read, the stored changes put on its bodies (the returned
    /// bodies are copies; <see cref="PhysicsModel.Parts"/> keep the game's). Problems (a body or a material the file
    /// no longer has) go to <paramref name="problems"/>.
    /// </summary>
    public static (PhysicsModel Model, PhysicsBody[] Bodies, string[] Codes) Apply(byte[] gameFile, PhysicsModelEdit? edit, List<string>? problems = null)
    {
        var model = PhysicsModel.Read(gameFile);
        var bodies = model.Parts.Select(p => p.Body.Clone()).ToArray();
        var codes = model.Materials.Select(m => m.Code).ToArray();
        if (edit == null)
            return (model, bodies, codes);
        foreach (var b in edit.Bodies)
        {
            if (b.Body < 0 || b.Body >= bodies.Length)
            {
                problems?.Add($"{edit.Path}: тела {b.Body} нет (в модели {bodies.Length})");
                continue;
            }
            if (b.Node != null && !string.Equals(b.Node, model.Parts[b.Body].NodeName, StringComparison.Ordinal))
                problems?.Add($"{edit.Path}: тело {b.Body} теперь у узла «{model.Parts[b.Body].NodeName}», а не «{b.Node}»");
            if (b.Mass is { } mass)
                bodies[b.Body].SetMass(mass);
            if (b.Factors is { Length: 4 } f)
            {
                if (f.Any(x => !float.IsFinite(x) || x <= 0))
                    problems?.Add($"{edit.Path}: тело {b.Body}: множители частиц должны быть больше 0");
                else
                    for (int i = 0; i < 4; i++)
                        bodies[b.Body].Factors[i] = f[i];
            }
            foreach (var l in b.Links ?? [])
            {
                try
                {
                    bodies[b.Body].SetLink(l.Link, l.Length, l.Strength, l.Softness);
                }
                catch (ArgumentException ex)
                {
                    problems?.Add($"{edit.Path}: тело {b.Body}: {ex.Message}");
                }
            }
        }
        foreach (var m in edit.Materials)
        {
            if (m.Material < 0 || m.Material >= codes.Length)
            {
                problems?.Add($"{edit.Path}: материала {m.Material} нет (в модели {codes.Length})");
                continue;
            }
            codes[m.Material] = m.Code;
        }
        return (model, bodies, codes);
    }

    /// <summary>The changed model file (only the changed bodies' and codes' bytes differ from the game's).</summary>
    public static byte[] Build(byte[] gameFile, PhysicsModelEdit edit, List<string>? problems = null)
    {
        var (model, bodies, codes) = Apply(gameFile, edit, problems);
        var changedBodies = edit.Bodies.Where(b => b.Body >= 0 && b.Body < bodies.Length).Select(b => (b.Body, bodies[b.Body]));
        var changedCodes = edit.Materials.Where(m => m.Material >= 0 && m.Material < codes.Length).Select(m => (m.Material, codes[m.Material]));
        return model.Patch(changedBodies, changedCodes);
    }

    /// <summary>The project's changed models as package changes for a test copy or a mod.</summary>
    public static List<BuiltLevel> BuildModels(GameData game, EckProject project, List<string>? problems = null)
    {
        var list = new List<BuiltLevel>();
        foreach (var edit in Load(project).Models.Where(m => !m.IsEmpty))
        {
            var data = Build(game.Read(edit.Path), edit, problems);
            list.Add(new BuiltLevel(File, edit.Path, data, edit.Bodies.Count + edit.Materials.Count)
            {
                Title = $"Физика модели «{edit.Entry}» ({Describe(edit)})",
            });
        }
        return list;
    }

    public static string Describe(PhysicsModelEdit edit)
    {
        var parts = new List<string>();
        int mass = edit.Bodies.Count(b => b.Mass != null), centre = edit.Bodies.Count(b => b.Factors != null);
        if (mass > 0)
            parts.Add($"масса: {mass}");
        if (centre > 0)
            parts.Add($"центр масс: {centre}");
        int links = edit.Bodies.Sum(b => b.Links?.Count ?? 0);
        if (links > 0)
            parts.Add($"связи: {links}");
        if (edit.Materials.Count > 0)
            parts.Add($"материалы: {edit.Materials.Count}");
        return string.Join(", ", parts);
    }

}
