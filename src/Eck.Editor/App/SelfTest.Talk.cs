using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Core.Mods;
using Eck.Core.Talk;
using Eck.Editor.Scene;

namespace Eck.Editor.App;

/// <summary>
/// Talks (0.9.50): a new one from «Разговор» of a creature, its lines and what comes of them changed in the window, the creature's
/// roles, the file of roles for the test copy and the mod, Ctrl+Z, a talk taken away.
/// </summary>
public sealed partial class SelfTest
{
    private async Task TalkChecks()
    {
        if (_window.Document is not { } doc || _window.Game is not { } game || _window.Project is not { } project)
        {
            Check("разговоры", false, "нет уровня или проекта");
            return;
        }
        var written = doc.Write();
        var creature = doc.Creatures.FirstOrDefault(c => doc.CharacterOf(c) is { } r && CharacterRecord.Roles(r) is { } l && l.Any(e => e.Id == 1) && TalkEdits.TalkOf(l) == 0) ??
                       doc.Creatures.First(c => doc.CharacterOf(c) is { } r && CharacterRecord.Roles(r) != null);
        List<RoleEntry> Roles() => CharacterRecord.Roles(doc.CharacterOf(creature)!)!;
        var before = Roles();
        T? Field<T>(string tag) where T : Control => _window.PropertyLines.SelectMany(l => l.GetLogicalDescendants().OfType<T>().Concat(l is T t ? [t] : [])).FirstOrDefault(c => Equals(c.Tag, tag));

        // 1. «＋ новый разговор…» in the creature's properties: made, given, opened
        _window.SelectEntry(_window.OpenedLevel!.Markers.First(m => ReferenceEquals(m.Record, creature)));
        await Frames(3);
        var choice = Field<ComboBox>("creature-talk");
        if (choice != null)
            choice.SelectedIndex = choice.ItemCount - 1;
        await Until(() => TalkEdits.TalkOf(Roles()) != 0, 10);
        await Frames(4);
        uint id = TalkEdits.TalkOf(Roles());
        var w = _window.ShowTalks();
        Check("«Разговор → ＋ новый разговор…» у существа: разговор в проекте, у существа — его роль первой, окно открыто на нём",
            choice != null && id != 0 && Roles()[0].Id == id && Roles().Skip(1).SequenceEqual(before, new SameRole()) && File.Exists(TalkEdits.PathOf(project, id)) && w?.Talk?.Id == id,
            $"роль {id}, роли {string.Join(" ", Roles().Select(r => r.Id))} (были {string.Join(" ", before.Select(r => r.Id))}); окно «{w?.Talk?.Name}»; {w?.StateText}");
        if (w?.Talk is not { } talk)
            return;
        await Frames(4);
        Check("темы — коробки со стрелками, реплики выбранной темы — деревом, замечаний нет",
            w.Canvas.DrawnBoxes == talk.Topics.Count && w.Canvas.DrawnArrows == 1 && w.ProblemsText == "Замечаний нет." && w.GetLogicalDescendants().OfType<TextBox>().Any(b => b.Text == talk.Topics[0].Lines[0].Texts[0].Text),
            $"коробок {w.Canvas.DrawnBoxes} из {talk.Topics.Count}, стрелок {w.Canvas.DrawnArrows}; «{w.ProblemsText}»");

        // 2. words typed over, an action chosen from the list, the answer put after another
        var line = talk.Topics[0].Lines[0];
        var box = w.GetLogicalDescendants().OfType<TextBox>().First(b => b.Text == line.Texts[0].Text);
        box.Focus();
        box.Text = "Стой! Кто идёт?";
        w.Canvas.Focus();
        await Frames(3);
        w.ChooseLine(line);
        await Frames(2);
        var act = w.GetLogicalDescendants().OfType<ComboBox>().FirstOrDefault(c => c.ItemsSource is IEnumerable<string> s && s.Contains("Идёт с игроком"));
        if (act != null)
            act.SelectedIndex = (act.ItemsSource as IEnumerable<string>)!.ToList().IndexOf("Идёт с игроком");
        await Until(() => line.Do.Length > 0, 5);
        await Frames(3);
        var saved = TalkEdits.Load(project).First(t => t.Id == id);
        PlainShot(w, "window_talk.png");
        Check("реплика поправлена в поле, действие выбрано из списка — в файле проекта сразу",
            saved.Topics[0].Lines[0].Texts[0].Text == "Стой! Кто идёт?" && TalkScripts.Find(TalkScripts.Actions, saved.Topics[0].Lines[0].Do)?.Kind.Key == "join",
            $"«{saved.Topics[0].Lines[0].Texts[0].Text}», действие «{TalkScripts.Say(TalkScripts.Actions, saved.Topics[0].Lines[0].Do)}»; {w.StateText}");
        w.Undo();
        await Frames(2);
        Check("Ctrl+Z в окне разговоров возвращает действие, слова остаются", w.Talk!.Topics[0].Lines[0].Do.Length == 0 && w.Talk.Topics[0].Lines[0].Texts[0].Text == "Стой! Кто идёт?",
            $"действие «{w.Talk.Topics[0].Lines[0].Do}», слова «{w.Talk.Topics[0].Lines[0].Texts[0].Text}»");

        // 3. a fault is named and not written; an event topic; the name of a topic follows into scripts
        w.Edit(t => t.Topics[1].Name = "Кто, ты");
        bool named = w.ProblemsText.StartsWith("Ошибка") && w.StateText.StartsWith("Ещё не сохранено") && TalkEdits.Load(project).First(t => t.Id == id).Topics[1].Name == "Кто ты";
        w.Undo();
        w.AddTopic(40, 320);
        await Frames(2);
        var way = w.GetLogicalDescendants().OfType<ComboBox>().First(c => c.ItemsSource is IEnumerable<string> s && s.Any(x => x.StartsWith("игрок: выбирает")));
        way.SelectedIndex = (way.ItemsSource as IEnumerable<string>)!.ToList().FindIndex(s => s.Contains("ранили"));
        await Until(() => w.Talk!.Topics[^1].Name == "DamageTaken", 5);
        await Frames(2);
        var ev = w.Talk!.Topics[^1];
        Check("ошибка в разговоре названа и в файл не идёт; тема «когда игрока ранили» — с именем события игры и ждёт его",
            named && ev is { Name: "DamageTaken", Kind: TalkTopicKind.CreatureStarts, Calls: 1 }, $"ошибка названа {named}; тема {ev.Name}, вызовов {ev.Calls}, {TalkTimes.DelayText(ev.Delay)}");

        // 3a. three phrases written beside one another (the user's point 42): named, put one after another at a click; read from a file — at once
        static TalkLine Says(int who, string text) => new() { Texts = [new TalkText(who, text)] };
        w.Edit(t => t.Topics.Add(new TalkTopic { Name = "Мясо", Flags = 14, X = 340, Y = 320, Lines = [Says(1, "Ты мясо?"), Says(2, "Я друг."), Says(1, "Бить мясо!")] }));
        int beside = w.Talk!.Topics.Count - 1;
        w.ChooseTopic(beside);
        await Frames(3);
        int red = w.GetLogicalDescendants().OfType<TextBlock>().Count(t => t.Text == "не прозвучит");
        bool told = w.ProblemsText.Contains("не прозвучит");
        PlainShot(w, "window_talk_beside.png");
        bool read = TalkOrder.LostFrom(TalkEdits.Load(project).First(t => t.Id == id).Topics[beside].Lines) == -1;
        w.GetLogicalDescendants().OfType<Button>().FirstOrDefault(b => Equals(b.Tag, "talk-straighten"))?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Frames(3);
        var chain = w.Talk.Topics[beside].Lines;
        Check("фразы, стоящие рядом, названы красным; «Поставить одну за другой» ставит каждую под ту, за которой она записана; из файла они и так идут одна за другой",
            red == 2 && told && read && chain.Count == 1 && chain[0].Then is [{ Then: [{ Texts: [{ Text: "Бить мясо!" }] }] }], $"красных {red}; {w.ProblemsText}; из файла {read}; фраз в начале {chain.Count}");
        // «＋» by the last phrase: the other side answers, its field waits for the words
        var plus = w.GetLogicalDescendants().OfType<Button>().LastOrDefault(b => Equals(b.Tag, "talk-next"));
        plus?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Frames(6);
        var next = chain[0].Then[0].Then[0].Then.SingleOrDefault();
        PlainShot(w, "window_talk_next.png");
        Check("«＋» у последней фразы: следом встаёт ответ другой стороны, поле уже ждёт слов", next != null && TalkOrder.Speaker(next) == 2 && ReferenceEquals(w.ChosenLine, next) && !w.ProblemsText.Contains("не прозвучит"),
            $"следом {(next == null ? "ничего" : TalkOrder.Speaker(next) == 2 ? "игрок" : "он")}; {w.ProblemsText}");

        // 4. into the test copy and the mod; the creature's roles are all known to it
        var built = TalkEdits.Build(game, project).SingleOrDefault();
        var roles = built == null ? null : CharacterRoles.Parse(built.Data);
        bool collected = ModBuilder.Collect(game, project).Levels.Any(l => l.Target.Equals(TalkEdits.Target));
        Check("разговор — в charroles.rdb для F5 и мода, рядом с ролями игры; отношение «приветлив» решает за существо",
            roles != null && roles.Has(id) && roles.Has(19) && Roles().All(r => roles.Has(r.Id)) && collected && roles.Attitude(Roles(), roles.PlayerRoles) is { By: var by, Disposition: 50 } && by == id,
            $"ролей {roles?.All.Count}; в моде {collected}; отношение {roles?.Attitude(Roles(), roles.PlayerRoles)}");

        // 5. «молчит» again, and the talk deleted from everybody
        choice = Field<ComboBox>("creature-talk");
        if (choice != null)
            choice.SelectedIndex = 0;
        await Until(() => TalkEdits.TalkOf(Roles()) == 0, 5);
        await Frames(2);
        bool silent = Roles().SequenceEqual(before, new SameRole());
        doc.Undo();
        await Frames(2);
        bool back = TalkEdits.TalkOf(Roles()) == id;
        w.GetLogicalDescendants().OfType<Button>().First(b => Equals(b.Content, "Удалить")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Frames(4);
        Check("«— молчит —» возвращает прежние роли, Ctrl+Z — разговор; «Удалить» убирает разговор из проекта и у существа",
            silent && back && !File.Exists(TalkEdits.PathOf(project, id)) && TalkEdits.TalkOf(Roles()) == 0 && TalkEdits.Build(game, project).Count == 0,
            $"молчит {silent}, вернулся {back}, файла нет {!File.Exists(TalkEdits.PathOf(project, id))}; {w.StateText}");
        w.Close();
        while (doc.CanUndo && !doc.Write().AsSpan().SequenceEqual(written))
            doc.Undo();
        await Frames(2);
        Check("после отмены — уровень как был", doc.Write().AsSpan().SequenceEqual(written), $"правок {doc.Edits}");
    }

    private sealed class SameRole : IEqualityComparer<RoleEntry>
    {
        public bool Equals(RoleEntry? a, RoleEntry? b) => a!.Id == b!.Id && a.Flags == b.Flags && a.Inherited == b.Inherited;
        public int GetHashCode(RoleEntry e) => (int)e.Id;
    }
}
