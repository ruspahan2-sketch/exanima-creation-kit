using System.Numerics;
using Avalonia.Controls;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;

namespace Eck.Editor.App;

/// <summary>
/// Links of mechanisms (0.9.0) in exanima01 from the self-test's project: copies of a lever (L105, it opens the gate
/// L100) and of a fire on a signal (L21, lever L99 lights it) are put by the start point; the copied lever is linked to
/// the copied fire in its «Цель» list — both get templates of their own, the originals keep theirs; a flag box; the
/// fire's «Им управляют»; undo to the byte, redo, save (the project checked in the game).
/// </summary>
public sealed partial class SelfTest
{
    private async Task LinkChecks()
    {
        var level = _window.OpenedLevel;
        var doc = _window.Document;
        if (level == null || doc?.LevelTemplates is not { } db0)
        {
            Check("«Связи» рычага", false, "уровня нет");
            return;
        }
        const uint L = RfcObjectInstance.LevelTemplateBit;
        var lever = level.Objects.FirstOrDefault(o => o.Instance.Ref == (L | 105));
        var fire = level.Objects.FirstOrDefault(o => o.Instance.Ref == (L | 21));
        if (lever == null || fire == null)
        {
            Check("«Связи» рычага", false, $"рычага L105: {lever != null}, огня L21: {fire != null}");
            return;
        }
        var before = doc.Write();
        int edits0 = doc.Edits;
        uint OpTarget(uint reference, LinkField f = LinkField.A) =>
            OperativeFields.Target(doc.LevelTemplates!.Part(reference & 0x3FFFFFFF, RdbPart.Operative)!, f);
        bool Line(string start) => _window.PropertyLines.OfType<TextBlock>().Any(t => t.Text?.TrimStart().StartsWith(start) == true);
        ComboBox? TargetList() => _window.PropertyLines.OfType<Grid>().SelectMany(g => g.Children.OfType<ComboBox>()).FirstOrDefault();

        // 1. the fire shows what drives it
        _window.SelectEntry(fire);
        await Frames(1);
        bool drivenBy = Line("Им управляют") && Line("Lever A01 (L99)");
        Check("«Связи» огня: им управляет рычаг L99", drivenBy, $"«{fire.Label}» L21, высота {fire.Position.Y:0}; рычаг L105 на высоте {lever.Position.Y:0}");

        // 2. copies by the start point: the fire up the screen, the lever beside it
        var fireCopy = (RfcObjectInstance)doc.Duplicate(fire.Instance, Matrix4x4.CreateTranslation(StoryStart.Player + new Vector3(-260, 15, 60)));
        var leverCopy = (RfcObjectInstance)doc.Duplicate(lever.Instance,
            lever.Instance.LocalMatrix * Matrix4x4.CreateTranslation(StoryStart.Player + new Vector3(-150, 110, -90) - lever.Instance.Position));
        await Until(() => (_window.Builder?.Pending ?? 1) == 0, 30);
        var leverObject = level.Objects.FirstOrDefault(o => ReferenceEquals(o.Instance, leverCopy));
        var fireObject = level.Objects.FirstOrDefault(o => ReferenceEquals(o.Instance, fireCopy));
        if (leverObject == null || fireObject == null)
        {
            Check("копии рычага и огня у начала", false, "копий нет в списке уровня");
            return;
        }

        // 3. the copied lever: its «Цель» list names the gate; the copied fire picked there
        _window.SelectEntry(leverObject);
        await Frames(1);
        var list = TargetList();
        string shown = list?.SelectedItem as string ?? "";
        bool picked = false;
        if (list?.ItemsSource is IReadOnlyList<string> labels)
        {
            int k = labels.ToList().FindIndex(l => l.StartsWith("огонь «"));
            if (k >= 0)
            {
                list.SelectedIndex = k;
                await Frames(2);
                picked = true;
            }
        }
        Check("«Цель» копии рычага: была решётка L100, выбран ближний огонь", shown.Contains("(L100)") && picked,
            $"было «{shown}»; список: {(list?.ItemsSource as IReadOnlyList<string>)?.Count} строк");
        Check("рычаг и огонь получили свои шаблоны, оригиналы — прежние", leverCopy.Ref != (L | 105) && fireCopy.Ref != (L | 21) &&
                                                                         OpTarget(leverCopy.Ref) == fireCopy.Ref && OpTarget(L | 105) == (L | 100) &&
                                                                         OpTarget(L | 99) == (L | 21) && lever.Instance.Ref == (L | 105) && fire.Instance.Ref == (L | 21),
            $"копия рычага {CharacterRecord.Code(leverCopy.Ref)} → {CharacterRecord.Code(OpTarget(leverCopy.Ref))}, копия огня {CharacterRecord.Code(fireCopy.Ref)}; " +
            $"L105 → {CharacterRecord.Code(OpTarget(L | 105))}, L99 → {CharacterRecord.Code(OpTarget(L | 99))}");

        // 4. a flag box: «Пружина» on and Ctrl+Z off again
        var spring = _window.PropertyLines.OfType<CheckBox>().FirstOrDefault(c => (c.Content as TextBlock)?.Text?.StartsWith("Пружина") == true);
        int flags0 = OperativeFields.Flags(doc.LevelTemplates!.Part(leverCopy.TemplateId, RdbPart.Operative)!);
        if (spring != null)
            spring.IsChecked = true;
        await Frames(2);
        int flags1 = OperativeFields.Flags(doc.LevelTemplates!.Part(leverCopy.TemplateId, RdbPart.Operative)!);
        _window.UndoEdit();
        await Frames(1);
        int flags2 = OperativeFields.Flags(doc.LevelTemplates!.Part(leverCopy.TemplateId, RdbPart.Operative)!);
        Check("галочка «Пружина» — флаг 0x2 рычага; Ctrl+Z снимает", spring != null && flags1 == (flags0 | 2) && flags2 == flags0,
            $"флаги 0x{flags0:X} → 0x{flags1:X} → 0x{flags2:X}");

        // 4b. (0.9.43) the timer in tenths of a second: 50 — «через 5 с…», the events of the level say it too; Ctrl+Z
        TextBox? Timer() => _window.PropertyLines.OfType<StackPanel>().Where(p => p.Children.OfType<TextBlock>().Any(t => t.Text == "Таймер"))
            .SelectMany(p => p.Children.OfType<TextBox>()).FirstOrDefault();
        string Seconds() => _window.PropertyLines.OfType<TextBlock>().FirstOrDefault(t => Equals(t.Tag, "lever-seconds"))?.Text ?? "";
        int timer0 = OperativeFields.Timer(doc.LevelTemplates!.Part(leverCopy.TemplateId, RdbPart.Operative)!);
        string untimed = Seconds();
        if (Timer() is { } timerBox)
        {
            timerBox.Text = "50";
            timerBox.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter });
        }
        await Until(() => OperativeFields.Timer(doc.LevelTemplates!.Part(leverCopy.TemplateId, RdbPart.Operative)!) == 50, 5);
        await Frames(2);
        int timer1 = OperativeFields.Timer(doc.LevelTemplates!.Part(leverCopy.TemplateId, RdbPart.Operative)!);
        string timed = Seconds();
        var said = LevelEvents.Of(doc.File, level.Objects, _window.Globals!).FirstOrDefault(e => ReferenceEquals(e.Subject.Instance, leverCopy))?.Then ?? "";
        _window.UndoEdit();
        await Frames(1);
        int timer2 = OperativeFields.Timer(doc.LevelTemplates!.Part(leverCopy.TemplateId, RdbPart.Operative)!);
        Check("«Таймер» рычага 50 — это 5 с: так написано у поля и в событиях уровня («сигнал → … через 5 с ручка сама вернётся»); Ctrl+Z возвращает",
            timer0 == 0 && untimed.StartsWith("Без таймера") && timer1 == 50 && timed.StartsWith("Через 5 с") && said.StartsWith("сигнал →") && said.Contains("через 5 с") && timer2 == timer0,
            $"таймер {timer0} → {timer1} → {timer2}; «{untimed}» → «{timed}»; событие «{said}»");

        // 5. the copied fire: driven by the copied lever
        _window.SelectEntry(fireObject);
        await Frames(1);
        string leverName = doc.LevelTemplates!.Name(leverCopy.TemplateId) ?? "";
        Check("«Им управляют» у копии огня — копия рычага", Line("Им управляют") && Line($"{leverName} ({CharacterRecord.Code(leverCopy.Ref)})"),
            $"«{leverName}» {CharacterRecord.Code(leverCopy.Ref)}");
        _window.SelectEntry(leverObject);
        await Frames(1);
        _window.ScrollPropertiesToEnd();
        await Frames(2);
        await WindowShot("window_links.png");

        // 5b. a pressure plate of the game (G310) right at the start point, linked to the copied fire: the character
        // starts standing on it, so the game run shows the link without a click
        var plate = doc.AddInstance(310, Matrix4x4.CreateTranslation(StoryStart.Player), "PressPlate U01");
        await Until(() => (_window.Builder?.Pending ?? 1) == 0, 30);
        var plateObject = level.Objects.FirstOrDefault(o => ReferenceEquals(o.Instance, plate));
        bool plateLinked = false;
        if (plateObject != null)
        {
            _window.SelectEntry(plateObject);
            await Frames(1);
            if (TargetList() is { ItemsSource: IReadOnlyList<string> plateLabels } plateList)
            {
                int k = plateLabels.ToList().FindIndex(l => l.Contains($"({CharacterRecord.Code(fireCopy.Ref)})"));
                if (k >= 0)
                {
                    plateList.SelectedIndex = k;
                    await Frames(2);
                    plateLinked = true;
                }
            }
        }
        uint plateSource = (plate.Ref & L) != 0 && doc.LevelTemplates!.Part(plate.TemplateId, RdbPart.Base) is { Length: >= 24 } pb ? BitConverter.ToUInt32(pb, 20) : 0;
        Check("нажимная плита G310 в точке начала → копия огня (своя копия шаблона игры)", plateLinked && (plate.Ref & L) != 0 && plateSource == 310 &&
                                                                                         OpTarget(plate.Ref) == fireCopy.Ref,
            $"плита {CharacterRecord.Code(plate.Ref)} (источник G{plateSource}) → {CharacterRecord.Code(plate.Ref != 0 && (plate.Ref & L) != 0 ? OpTarget(plate.Ref) : 0)}; " +
            $"в ({plate.Position.X:0}, {plate.Position.Y:0}, {plate.Position.Z:0})");

        // 6. undo all: the level to the byte; redo; saved into the project
        int edits = doc.Edits;
        while (doc.Edits > edits0 && doc.CanUndo)
            _window.UndoEdit();
        await Frames(1);
        bool same = doc.Write().AsSpan().SequenceEqual(before);
        Check("Ctrl+Z до конца: связи как были, байт в байт", same, $"правок отменено {edits - edits0}");
        while (doc.CanRedo)
            _window.RedoEdit();
        await Until(() => (_window.Builder?.Pending ?? 1) == 0, 30);
        bool saved = _window.SaveLevel();
        var reread = RfcReader.Parse(doc.Write());
        var table = RdbDatabase.Parse(reread.ObjectDb!.Templates!);
        uint inFile = OperativeFields.Target(table.Part(leverCopy.TemplateId, RdbPart.Operative)!, LinkField.A);
        uint plateInFile = (plate.Ref & L) != 0 && table.Part(plate.TemplateId, RdbPart.Operative) is { } pop ? OperativeFields.Target(pop, LinkField.A) : 0;
        Check("Ctrl+S: связи «рычаг → огонь» и «плита → огонь» у начала записаны в проект", saved && !doc.Dirty && inFile == fireCopy.Ref &&
                                                                         plateInFile == fireCopy.Ref &&
                                                                         reread.ObjectDb!.Instances.Count(i => i.Ref == fireCopy.Ref) == 1,
            $"в файле: {CharacterRecord.Code(leverCopy.Ref)} → {CharacterRecord.Code(inFile)}, плита {CharacterRecord.Code(plate.Ref)} → {CharacterRecord.Code(plateInFile)}; " +
            $"рычаг в ({leverCopy.Position.X:0}, {leverCopy.Position.Y:0}, {leverCopy.Position.Z:0}), огонь в ({fireCopy.Position.X:0}, {fireCopy.Position.Y:0}, {fireCopy.Position.Z:0})");
        _window.Select(null);
    }
}
