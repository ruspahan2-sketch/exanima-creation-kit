using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Eck.Core.Formats.Rpk;
using Eck.Core.Game;
using Eck.Core.Levels;
using Eck.Core.Mods;
using Eck.Core.Playtest;
using Eck.Core.Powers;
using Eck.Editor.Ui;

namespace Eck.Editor.App;

/// <summary>
/// «Способности» (spec §8, 0.9.14): the game's power trees in their window with the game's icons; a rename typed in, a
/// technique chosen, a power of one's own added, a prerequisite picked and undone, a cost set — each in the project at
/// once; the parts F5 builds the test copy from (the tree in the package, the cost in the copy's exe) checked without
/// building a whole copy; the mind tree; «Как в игре» takes the project's tree away.
/// </summary>
public sealed partial class SelfTest
{
    private async Task PowerChecks()
    {
        if (_window.Project is not { } project || _window.Game is not { } game)
        {
            Check("окно «Способности»", false, "нет проекта или игры");
            return;
        }
        var menu = _window.GetLogicalDescendants().OfType<MenuItem>().FirstOrDefault(m => m.Header as string == "Редакторы");
        var headers = menu?.Items.OfType<MenuItem>().Select(m => m.Header?.ToString() ?? "").ToList() ?? [];
        var w = _window.ShowPowers();
        if (w == null)
        {
            Check("окно «Способности»", false, "не открылось");
            return;
        }
        await Until(() => w.HasIcons(PowerDomain.Force), 30);
        await Frames(2);
        var tree = w.Tree;
        Check("меню «Редакторы» → «Способности»: дерево «Сила» как в игре, значки игры, стоимость 33 сил из exe",
            menu != null && tree?.Nodes.Count == 17 && !w.FromProject && w.HasIcons(PowerDomain.Force) && w.ExeCosts?.Count == 33,
            $"меню: {string.Join(", ", headers)}; узлов {tree?.Nodes.Count}, из проекта {w.FromProject}, значки {w.HasIcons(PowerDomain.Force)}, " +
            $"стоимостей {w.ExeCosts?.Count}; {w.ProblemsText}");
        if (tree == null)
            return;
        PlainShot(w, "powers_force.png");

        // 1. a name typed in goes into the project at once
        var wave = tree.Nodes[2];
        w.Select(wave);
        await Frames(1);
        T? Field<T>(string tag) where T : Control => w.Properties.GetLogicalDescendants().OfType<T>().FirstOrDefault(c => Equals(c.Tag, tag));
        if (Field<TextBox>("name") is { } name)
        {
            name.Text = "Big Wave";
            name.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, Source = name });
        }
        await Frames(2);
        var saved = PowerEdits.ProjectTree(project, PowerDomain.Force);
        Check("«Wave» переименован в «Big Wave» — сразу в проекте (powers/pwr_force.pwr)",
            saved?.NameOf(saved.Nodes[2]) == "Big Wave" && w.FromProject && saved.NameOf(saved.Nodes[0]) == "Blast",
            $"в файле: «{saved?.NameOf(saved.Nodes[2])}», корень «{saved?.NameOf(saved.Nodes[0])}»; {w.StateText}");

        // 2. the Insight technique: Expansion → none
        if (Field<ComboBox>("technique") is { } technique)
            technique.SelectedIndex = 0;
        await Until(() => PowerEdits.ProjectTree(project, PowerDomain.Force)?.Nodes[2].Key.Technique == 0, 5);
        saved = PowerEdits.ProjectTree(project, PowerDomain.Force);
        Check("техника «Расширение» → «нет»: ключ 20000204 → 00000204 в проекте",
            saved?.Nodes[2].Key.Value == 0x00000204,
            $"ключ в файле {saved?.Nodes[2].Key}");

        // 3. a power of one's own, linked to Wave; then Blast picked as a second prerequisite, the ring refused, undone
        var own = w.AddPower(null);
        await Frames(1);
        saved = PowerEdits.ProjectTree(project, PowerDomain.Force);
        bool ownOk = own != null && saved?.Nodes.Count == 18 && saved.Nodes[17].Links.Single().RawTarget == 3 && PowerCatalog.Find(saved.Nodes[17].Key) == null;
        w.Select(own);
        w.StartPicking();
        bool picking = w.Canvas.PickMode;
        bool linked = w.AddPrerequisite(w.Tree!.Nodes[0]);
        w.Select(w.Tree.Nodes[0]);
        bool ring = w.AddPrerequisite(own!);
        saved = PowerEdits.ProjectTree(project, PowerDomain.Force);
        int links = saved?.Nodes[17].Links.Count ?? -1;
        w.Undo();
        await Frames(1);
        var afterUndo = PowerEdits.ProjectTree(project, PowerDomain.Force);
        Check("своя сила добавлена (×: игра не применяет), требование «Blast» выбрано на дереве, круг отклонён, Ctrl+Z убрал требование",
            ownOk && picking && linked && !ring && links == 2 && afterUndo?.Nodes[17].Links.Count == 1 && afterUndo.Nodes.Count == 18,
            $"узлов {saved?.Nodes.Count}, требований у своей {links} → после отмены {afterUndo?.Nodes[17].Links.Count}; выбор на дереве {picking}; круг {(ring ? "принят!" : "отклонён")}");
        w.Select(w.Tree.Nodes[17]);
        await Frames(1);
        PlainShot(w, "powers_own.png");
        w.RemoveSelected();
        await Frames(1);
        Check("своя сила убрана: в проекте снова 17 узлов", PowerEdits.ProjectTree(project, PowerDomain.Force)?.Nodes.Count == 17,
            $"узлов {PowerEdits.ProjectTree(project, PowerDomain.Force)?.Nodes.Count}");

        await PowerLines(w);

        // 4. the cost of Blast: 10 % → 5 % (costs.json), shown in the panel
        w.Select(w.Tree!.Nodes[0]);
        await Frames(1);
        var cost = Field<NumericUpDown>("cost");
        decimal? before = cost?.Value;
        if (cost != null)
            cost.Value = 5;
        await Until(() => PowerEdits.LoadCosts(project).Get(0x201) != null, 5);
        var costs = PowerEdits.LoadCosts(project);
        Check("стоимость «Взрыв» 10 % → 5 % фокуса — в проекте (powers/costs.json)",
            before == 10 && costs.Get(0x201) == 0.05f && Field<NumericUpDown>("cost")?.Value == 5,
            $"было {before}, в файле {costs.Get(0x201)}; {w.StateText}");

        // 5. what F5 builds from: the tree as Resource.rpk's pwr_force.pwr, the cost in the copy's own exe
        var trees = PowerEdits.BuildTrees(project);
        bool packageOk = false;
        string packageInfo = "";
        try
        {
            using var archive = RpkArchive.Open(Path.Combine(game.Install.Directory, "Resource.rpk"));
            var over = LevelPlaytest.Overrides(trees).Single();
            var item = over.BuildItems(archive).Single(i => i.Name == "pwr_force.pwr");
            using var ms = new MemoryStream();
            item.Data.CopyTo(ms);
            var mine = File.ReadAllBytes(PowerEdits.TreePath(project, PowerDomain.Force));
            packageOk = ms.ToArray().AsSpan().SequenceEqual(mine) && trees.Single().Title?.StartsWith("Дерево сил") == true;
            packageInfo = $"{over.PackageFileName}/{item.Name} {ms.Length} байт = файл проекта: {packageOk}";
        }
        catch (Exception ex)
        {
            packageInfo = ex.Message;
        }
        string exeInfo;
        bool exeOk = false;
        var exeDir = Path.Combine(_dir, "power_exe");
        try
        {
            Directory.CreateDirectory(exeDir);
            var exePath = Path.Combine(exeDir, GameInstall.ExeName);
            File.Copy(Path.Combine(game.Install.Directory, GameInstall.ExeName), exePath, true);
            File.WriteAllText(Path.Combine(exeDir, PlaytestBuilder.MarkerFile), "self-test");
            var patches = PowerEdits.BuildCosts(project);
            var problem = ExePatching.Apply(exePath, patches);
            var read = PowerCatalog.ReadCosts(File.ReadAllBytes(exePath));
            exeOk = problem == null && patches.Count == 1 && read?[0x201] == 0.05f && read[0x202] == 0.10f;
            exeInfo = problem ?? $"правок {patches.Count}: {string.Join("; ", patches.Select(p => p.What))}; в копии exe «Взрыв» {read?[0x201]}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            exeInfo = ex.Message;
        }
        finally
        {
            try { Directory.Delete(exeDir, true); }
            catch (IOException) { }
        }
        // the mod carries both since 0.9.51: the tree as a file, the cost as a number its installer puts into the exe of the copy
        var inMod = ModBuilder.Collect(game, project);
        var modLine = inMod.Numbers?.Lines().FirstOrDefault(l => l.StartsWith("Стоимость сил", StringComparison.Ordinal));
        Check("F5: дерево идёт в Resource.rpk копии, стоимость — в её Exanima.exe; в мод — и дерево, и стоимость",
            packageOk && exeOk && inMod.Notes.Count == 0 && inMod.Numbers?.Powers?.Get(0x201) == 0.05f && modLine?.Contains("Взрыв 5 %") == true,
            $"{packageInfo}; {exeInfo}; мод: {modLine}");

        // 6. the mind tree with its icons
        w.ShowDomain(PowerDomain.Mind);
        await Until(() => w.HasIcons(PowerDomain.Mind), 30);
        await Frames(2);
        Check("домен «Разум»: 23 узла, 16 применяет игра, значки thmmndico1",
            w.Tree?.Nodes.Count == 23 && w.Tree.Nodes.Count(n => PowerCatalog.Find(n.Key) != null) == 16 && w.HasIcons(PowerDomain.Mind),
            $"узлов {w.Tree?.Nodes.Count}; значки {w.HasIcons(PowerDomain.Mind)}");
        PlainShot(w, "powers_mind.png");

        // 7. «Как в игре»: the project's force tree goes to backups, the cost back to the game's
        w.ShowDomain(PowerDomain.Force);
        await Frames(1);
        w.ResetToGame();
        if (PowerCatalog.Find(0x201) is { } blast)
            w.SetCost(blast, null);
        await Frames(1);
        Check("«Как в игре»: правка дерева убрана (файл — в backups), стоимость снова игры",
            !w.FromProject && PowerEdits.ChangedTrees(project).Count == 0 && PowerEdits.LoadCosts(project).Costs.Count == 0 &&
            Directory.GetFiles(project.BackupDirectory, "pwr_force.pwr.*.removed.bak").Length >= 1 && w.Tree?.NameOf(w.Tree.Nodes[2]) == "Wave",
            $"изменённых деревьев {PowerEdits.ChangedTrees(project).Count}, стоимостей {PowerEdits.LoadCosts(project).Costs.Count}; узел 3 «{w.Tree?.NameOf(w.Tree.Nodes[2])}»");
        w.Close();
    }

    /// <summary>The mouse in the tree (0.9.68): an end of a line round its circle and over to another node, a node with all that grows from it.</summary>
    private async Task PowerLines(PowersWindow w)
    {
        var project = _window.Project!;
        var view = w.Canvas;
        PowerTree Saved() => PowerEdits.ProjectTree(project, PowerDomain.Force)!;
        int undo = w.UndoCount;
        // a line in the middle of the tree: its node needs one other node, which is not the root
        var tree = w.Tree!;
        var root = tree.Nodes[0];
        var node = tree.Nodes.First(n => n.Links.Count == 1 && n.Links[0].Target is { } t && t != root && !tree.Dependents(n).Any());
        int index = tree.Nodes.IndexOf(node);
        var link = node.Links[0];
        var needed = link.Target!;
        w.Select(node);
        await Frames(2);

        // 1. the dot at the node is dragged round its circle: the line comes out on the right
        var end = new PowerTreeCanvas.LineEnd(node, link, false);
        var dot = view.ScreenOf(end);
        bool found = view.EndAt(dot) is { AtNeeded: false } e && e.Link == link;
        PowerDrag(w, dot, view.ScreenOf(node) + new Vector(PowerTreeCanvas.Radius * view.Zoom + 12, 0));
        await Frames(2);
        float turned = Saved().Nodes[index].Links[0].CurveA;
        PlainShot(w, "powers_line.png");
        Check("дерево: точка на конце линии тянется мышью вокруг круга — линия выходит из него справа, правка в проекте",
            found && Math.Abs(turned - 0.25f) < 0.01f && w.UndoCount == undo + 1, $"точка найдена {found}, угол {turned:0.###} оборота (вправо — 0,25); {w.StateText}");

        // 2. a double click makes it straight
        PowerDrag(w, view.ScreenOf(end), view.ScreenOf(end), clicks: 2);
        await Frames(1);
        bool straight = PowerTree.IsStraight(Saved().Nodes[index], Saved().Nodes[index].Links[0]);

        // 3. the other end is put on the root: the node needs the root now; then on one of its own kind of a ring: refused
        PowerDrag(w, view.ScreenOf(end with { AtNeeded = true }), view.ScreenOf(root));
        await Frames(2);
        bool over = Saved().Nodes[index].Links.Single().RawTarget == 1;
        var parent = tree.Nodes.First(n => n != root && tree.Dependents(n).Any());
        var child = tree.Dependents(parent).First();
        var up = parent.Links[0];
        PowerDrag(w, view.ScreenOf(new PowerTreeCanvas.LineEnd(parent, up, true)), view.ScreenOf(child));
        await Frames(1);
        bool refused = w.StateText.Contains("получился бы круг") && up.Target != child;
        Check("дерево: двойной щелчок по точке — линия ровная; конец линии брошен на корень — узел требует корень; бросок, от которого вышел бы круг, отклонён",
            straight && over && refused, $"ровная {straight}, требует узел {Saved().Nodes[index].Links.Single().RawTarget}, отклонён {refused}; {w.StateText}");

        // 4. Shift: a node with its branch; the straight lines to it stay straight; Esc in the middle brings all back
        var branch = tree.Branch(parent);
        var was = tree.Nodes.ToDictionary(n => n, n => (n.X, n.Y));
        double step = 40 / view.Zoom;
        PowerDrag(w, view.ScreenOf(parent), view.ScreenOf(parent) + new Vector(40, 0), KeyModifiers.Shift);
        await Frames(2);
        bool together = tree.Nodes.All(n => Math.Abs(n.X - was[n].X - (branch.Contains(n) ? step : 0)) < 0.05 && Math.Abs(n.Y - was[n].Y) < 0.05);
        PlainShot(w, "powers_branch.png");
        PowerDrag(w, view.ScreenOf(parent), view.ScreenOf(parent) + new Vector(0, 60), KeyModifiers.None, stop: true);
        await Frames(1);
        bool back = tree.Nodes.All(n => Math.Abs(n.Y - was[n].Y) < 0.05);
        Check("дерево: с Shift узел едет со всей веткой, остальные стоят; Esc посреди движения возвращает всё на место",
            branch.Count > 1 && branch.Count < tree.Nodes.Count && together && back, $"в ветке {branch.Count} из {tree.Nodes.Count}; поехала только она {together}; Esc {back}; {w.StateText}");

        // 5. all of it undone, one by one
        for (int i = 0; i < 30 && w.UndoCount > undo; i++)
            w.Undo();
        await Frames(2);
        var last = Saved().Nodes[index];
        Check("дерево: Ctrl+Z вернул всё, что сделала мышь", w.UndoCount == undo && last.Links.Single().RawTarget == tree.Number(needed) && Saved().Nodes.Select(n => (n.X, n.Y)).SequenceEqual(was.Values),
            $"правок осталось {w.UndoCount} (было {undo}), требует узел {last.Links.Single().RawTarget}");
    }

    /// <summary>The left button of the mouse from one place of the tree to another (<paramref name="stop"/> — Esc before it is let go).</summary>
    private void PowerDrag(PowersWindow w, Point from, Point to, KeyModifiers keys = KeyModifiers.None, int clicks = 1, bool stop = false)
    {
        var view = w.Canvas;
        void Send(RoutedEvent what, Point p, PointerUpdateKind kind, RawInputModifiers held)
        {
            var at = view.TranslatePoint(p, w) ?? default;
            var props = new PointerPointProperties(held, kind);
            view.RaiseEvent(what == InputElement.PointerPressedEvent ? new PointerPressedEventArgs(view, _pointer, w, at, 0, props, keys, clicks)
                : what == InputElement.PointerReleasedEvent ? new PointerReleasedEventArgs(view, _pointer, w, at, 0, props, keys, MouseButton.Left)
                : new PointerEventArgs(what, view, _pointer, w, at, 0, props, keys));
        }
        Send(InputElement.PointerPressedEvent, from, PointerUpdateKind.LeftButtonPressed, RawInputModifiers.LeftMouseButton);
        for (int i = 1; i <= 6 && from != to; i++)
            Send(InputElement.PointerMovedEvent, from + (to - from) * (i / 6.0), PointerUpdateKind.Other, RawInputModifiers.LeftMouseButton);
        if (stop)
            view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape, Source = view });
        Send(InputElement.PointerReleasedEvent, to, PointerUpdateKind.LeftButtonReleased, RawInputModifiers.None);
    }
}
