using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.IO;
using Eck.Core.Levels;
using Eck.Core.Playtest;
using Eck.Core.Projects;

namespace Eck.Core.Powers;

/// <summary>A changed focus cost of a power (by identity); <see cref="Name"/> only helps reading the file.</summary>
public sealed class PowerCostEdit
{
    public uint Identity { get; set; }
    public string? Name { get; set; }
    public float Cost { get; set; }
}

/// <summary>The project's changed power costs (<c>powers/costs.json</c>).</summary>
public sealed class PowerCosts
{
    public const int CurrentFormat = 1;
    public int Format { get; set; } = CurrentFormat;
    public List<PowerCostEdit> Costs { get; set; } = new();

    public float? Get(uint identity) => Costs.FirstOrDefault(c => c.Identity == identity)?.Cost;

    /// <summary>Sets a cost (null or the game's own — back to the game's). True when something changed.</summary>
    public bool Set(uint identity, float? cost)
    {
        var power = PowerCatalog.Find(identity) ?? throw new ArgumentException($"Силы {identity:X} нет в таблицах игры");
        if (cost is { } c && (float.IsNaN(c) || c < PowerCatalog.MinCost || c > PowerCatalog.MaxCost))
            throw new ArgumentOutOfRangeException(null, $"{power.Russian}: стоимость {c:0.###} вне 0…1 (доля фокуса)");
        var entry = Costs.FirstOrDefault(e => e.Identity == power.Identity);
        if (cost == null || cost.Value == power.Cost)
            return entry != null && Costs.Remove(entry);
        if (entry == null)
        {
            Costs.Add(new PowerCostEdit { Identity = power.Identity, Name = power.English, Cost = cost.Value });
            Costs.Sort((a, b) => a.Identity.CompareTo(b.Identity));
            return true;
        }
        if (entry.Cost == cost.Value)
            return false;
        entry.Cost = cost.Value;
        return true;
    }

    /// <summary>The exe changes for a test copy; unknown identities are left out with a note.</summary>
    public List<ExePatch> Patches(List<string>? skipped = null)
    {
        var list = new List<ExePatch>();
        foreach (var c in Costs)
        {
            if (PowerCatalog.Find(c.Identity) is not { } power || power.Identity != c.Identity)
            {
                skipped?.Add($"сила {c.Identity:X} ({c.Name}) не известна комплекту");
                continue;
            }
            if (float.IsNaN(c.Cost) || c.Cost < PowerCatalog.MinCost || c.Cost > PowerCatalog.MaxCost)
            {
                skipped?.Add($"{power.Russian}: стоимость {c.Cost} вне 0…1");
                continue;
            }
            list.Add(PowerCatalog.CostPatch(power, c.Cost));
        }
        return list;
    }
}

/// <summary>
/// The project's changes to the game's powers: whole edited trees (<c>powers/pwr_&lt;domain&gt;.pwr</c>, each replaces
/// the game's file of Resource.rpk in a test copy or a mod) and focus costs (<c>powers/costs.json</c>, written into the
/// test copy's own Exanima.exe — build V 0.9.5.2g only; a mod cannot carry them). The game's files are never touched.
/// </summary>
public static class PowerEdits
{
    public const string Folder = "powers";
    public const string CostsFile = "powers/costs.json";

    public static AssetPath Target(PowerDomain domain) => new("Resource.rpk", PowerKey.FileName(domain));

    public static string RelativeTree(PowerDomain domain) => $"{Folder}/{PowerKey.FileName(domain)}";

    public static string TreePath(EckProject project, PowerDomain domain) => project.ScenePath(RelativeTree(domain));

    /// <summary>The game's tree of a domain (from the player's game, read-only).</summary>
    public static PowerTree GameTree(GameData game, PowerDomain domain) => PowerTree.Parse(game.Read(Target(domain)));

    /// <summary>The project's tree of a domain, null when the project does not change it.</summary>
    public static PowerTree? ProjectTree(EckProject project, PowerDomain domain)
    {
        var path = TreePath(project, domain);
        return File.Exists(path) ? PowerTree.Parse(File.ReadAllBytes(path)) : null;
    }

    /// <summary>Domains whose tree the project changes.</summary>
    public static List<PowerDomain> ChangedTrees(EckProject project) =>
        PowerKey.FileDomains.Where(d => File.Exists(TreePath(project, d))).ToList();

    /// <summary>Writes a tree into the project (the previous file goes to <c>backups/</c>). Refuses a tree the game would choke on.</summary>
    public static void SaveTree(EckProject project, PowerDomain domain, PowerTree tree)
    {
        if (tree.Problems(domain).FirstOrDefault(p => p.Fatal) is { } bad)
            throw new InvalidDataException("Дерево не сохранено: " + bad.Text);
        var data = tree.Write();
        // read back: the bytes must parse to the same tree
        var check = PowerTree.Parse(data);
        if (check.Nodes.Count != tree.Nodes.Count || !check.Write().AsSpan().SequenceEqual(data))
            throw new InvalidDataException("Дерево не сохранено: записанный файл не читается обратно тем же");
        var path = TreePath(project, domain);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Backup(project, path, "");
        SafeFiles.WriteAllBytes(path, data);
        Log.Info("powers", $"Дерево сил «{PowerKey.DomainName(domain)}» сохранено в проект «{project.Name}»: {tree.Nodes.Count} узлов, {data.Length:N0} байт");
        project.Note($"Способности: дерево «{PowerKey.DomainName(domain)}» сохранено ({tree.Nodes.Count} узлов)");
    }

    /// <summary>Drops the project's tree of a domain (the file goes to <c>backups/</c>): the game's tree is used again.</summary>
    public static bool RemoveTree(EckProject project, PowerDomain domain)
    {
        var path = TreePath(project, domain);
        if (!File.Exists(path))
            return false;
        Backup(project, path, ".removed");
        File.Delete(path);
        Log.Info("powers", $"Из проекта «{project.Name}» убрана правка дерева сил «{PowerKey.DomainName(domain)}» (файл — в backups)");
        return true;
    }

    public static PowerCosts LoadCosts(EckProject project)
    {
        var path = project.ScenePath(CostsFile);
        if (!File.Exists(path))
            return new PowerCosts();
        var costs = EckJson.Load<PowerCosts>(path);
        if (costs.Format > PowerCosts.CurrentFormat)
            throw new InvalidDataException($"{CostsFile}: формат {costs.Format} новее, чем знает комплект ({PowerCosts.CurrentFormat})");
        return costs;
    }

    /// <summary>Writes the costs (previous file to <c>backups/</c>); none — the file is removed (kept as a backup).</summary>
    public static void SaveCosts(EckProject project, PowerCosts costs)
    {
        var path = project.ScenePath(CostsFile);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Directory.CreateDirectory(project.BackupDirectory);
        if (costs.Costs.Count == 0)
        {
            if (File.Exists(path))
            {
                EckJson.Save(path, costs, project.BackupDirectory);
                File.Delete(path);
            }
            return;
        }
        EckJson.Save(path, costs, project.BackupDirectory);
        Log.Info("powers", $"Стоимость сил сохранена в проект «{project.Name}»: изменено {costs.Costs.Count}");
        project.Note($"Способности: стоимость сил сохранена (изменено {costs.Costs.Count})");
    }

    /// <summary>
    /// The project's trees as package changes for a test copy or a mod (one per changed domain; a tree with a fatal
    /// problem is refused).
    /// </summary>
    public static List<BuiltLevel> BuildTrees(EckProject project)
    {
        var list = new List<BuiltLevel>();
        var changed = ChangedTrees(project).ToList();
        var moves = changed.Count == 0 ? [] : Abilities.AbilityEdits.Load(project).Where(a => a.IsMove).ToList();
        foreach (var d in changed)
        {
            var data = File.ReadAllBytes(TreePath(project, d));
            var tree = PowerTree.Parse(data);
            // (moves of the body that a tree laid out before 0.9.77 has: they are learned in the window of skills now)
            if (Abilities.AbilityEdits.TakeOut(tree, moves))
                data = tree.Write();
            if (tree.Problems(d).FirstOrDefault(p => p.Fatal) is { } bad)
                throw new InvalidDataException($"{RelativeTree(d)}: {bad.Text}");
            list.Add(new BuiltLevel(RelativeTree(d), Target(d), data, tree.Nodes.Count)
            {
                Title = $"Дерево сил «{PowerKey.DomainName(d)}» ({tree.Nodes.Count} узлов)",
            });
        }
        return list;
    }

    /// <summary>The exe changes of the project's costs for a test copy (empty when it changes none).</summary>
    public static List<ExePatch> BuildCosts(EckProject project, List<string>? skipped = null) => LoadCosts(project).Patches(skipped);

    private static void Backup(EckProject project, string path, string suffix)
    {
        if (!File.Exists(path))
            return;
        try
        {
            Directory.CreateDirectory(project.BackupDirectory);
            var name = Path.GetFileName(path);
            SafeFiles.Copy(path, Path.Combine(project.BackupDirectory, $"{name}.{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}{suffix}.bak"));
            foreach (var old in new DirectoryInfo(project.BackupDirectory).GetFiles(name + ".*.bak")
                         .OrderByDescending(f => f.Name, StringComparer.Ordinal).Skip(10))
                old.Delete();
        }
        catch (IOException ex)
        {
            Log.Warn("powers", $"Не удалось сделать резервную копию {path}: {ex.Message}");
        }
    }
}
