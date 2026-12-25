using System.Numerics;
using System.Text;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Eck.Core.Characters;
using Eck.Core.Levels;
using Eck.Core.Mods;
using Eck.Core.Playtest;
using Eck.Core.Projects;
using Eck.Core.Talk;
using Eck.Editor.Scene;
using Eck.Editor.Ui;

namespace Eck.Editor.App;

/// <summary>
/// Who a creature is to the player (0.9.55, the user's points 20–22): a foe by its own role, a companion by a click — its role, its side, the colour in
/// the list, the ring under it, one step back; two at once; what the copy of the game and the mod get, and the file of the module.
/// </summary>
public sealed partial class SelfTest
{
    private async Task TieChecks()
    {
        if (_window.Document is not { } doc || _window.Game is not { } game)
            return;
        int edits = doc.Edits;
        var races = RaceStats.Read(game.Read(RaceStats.Target));
        var here = StoryStart.Player with { Y = 0 };
        RfcCreatureOf(_window.AddRace(4, races.First(r => r.Id == 4).Title, here + new Vector3(-260, 0, -120)), out var ogre);
        await Until(() => _window.Builder?.Pending == 0 && Ties().Count == 4, 60);
        await Frames(4);

        List<ToggleButton> Ties() => _window.PropertyLines.SelectMany(l => l.GetLogicalDescendants().Prepend(l)).OfType<ToggleButton>().Where(b => b.Tag is string t && t.StartsWith("tie-", StringComparison.Ordinal)).ToList();
        PlayerTie? Pressed() => Ties().FirstOrDefault(b => b.IsChecked == true)?.Tag is string t ? Enum.Parse<PlayerTie>(t["tie-".Length..]) : null;
        void Press(PlayerTie tie) => Ties().First(b => Equals(b.Tag, "tie-" + tie)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        int Ring(PlayerTie tie) => _window.World.Lines.Count(l => MathF.Abs(l.Color.X - MainWindow.TieColor(tie).R / 255f) < 0.002f && MathF.Abs(l.Color.Z - MainWindow.TieColor(tie).B / 255f) < 0.002f);

        // 1. what it is by itself, then a companion by a click
        var by = Pressed();
        int rings = Ring(PlayerTie.Companion);
        Press(PlayerTie.Companion);
        await Until(() => Pressed() == PlayerTie.Companion && Ring(PlayerTie.Companion) > 0, 20);
        await Until(() => _window.Builder?.Pending == 0, 30);
        await Frames(6);
        var list = CharacterRecord.Roles(doc.CharacterOf(ogre)!)!;
        var roles = TalkEdits.Roles(game, _window.Project);
        float thinks = roles.Attitude(list, roles.PlayerRoles).Disposition;
        bool companion = PlayerTies.Of(list) == PlayerTie.Companion && list[0].Id == PlayerTies.Find(PlayerTie.Companion)!.Id && thinks == 100 && _window.TieOf(ogre) is { Chosen: true };
        await WindowShot("window_tie.png");
        Check("«Кто он игроку»: огр из библиотеки — по своей роли, щелчок «Компаньон» — роль, цвет в списке, кольцо под ногами",
            by != null && companion && rings == 0 && Ring(PlayerTie.Companion) == 160 && Ties().Count == 4,
            $"был {by}, стал {_window.TieOf(ogre)}, роли {roles.Describe(list)}, к игроку {thinks:+0;-0}, линий кольца {Ring(PlayerTie.Companion)}; {_window.StatusText}");

        // 2. many at once, one step back
        var others = doc.Creatures.Where(c => !c.HasPose && doc.CharacterOf(c) != null).Take(3).ToList();
        if (others.Count < 2)
        {
            _window.AddRace(2, races.First(r => r.Id == 2).Title, here + new Vector3(260, 0, -120));
            await Until(() => _window.Builder?.Pending == 0, 60);
            others = doc.Creatures.Where(c => !c.HasPose && doc.CharacterOf(c) != null).Take(3).ToList();
        }
        var before = others.Select(c => _window.TieOf(c)?.Tie).ToList();
        _window.SetSelection(others.Select(c => (object)_window.OpenedLevel!.Markers.First(m => ReferenceEquals(m.Record, c))).ToList());
        await Frames(4);
        bool four = Ties().Count == 4;
        if (four)
            Press(PlayerTie.Neutral);
        await Until(() => others.All(c => _window.TieOf(c)?.Tie == PlayerTie.Neutral), 10);
        await Frames(4);
        bool neutral = others.All(c => _window.TieOf(c) is { Tie: PlayerTie.Neutral, Chosen: true });
        await WindowShot("window_ties.png");
        doc.Undo();
        await Frames(4);
        bool back = others.Select(c => _window.TieOf(c)?.Tie).SequenceEqual(before);
        Check("нескольким сразу: «Нейтральный» всем выбранным, Ctrl+Z возвращает одним шагом", four && neutral && back,
            $"выбрано {others.Count}, кнопок {(four ? 4 : 0)}, стали {neutral}, вернулись {back} ({string.Join(", ", before)})");

        // 3. what the game gets: the roles in its file, the file of the module with whose body to begin in; the mod has the roles as well
        var level = new BuiltLevel("check", StoryStart.Level, doc.Write(), 1);
        var project = _window.Project ?? EckProject.Create(Path.Combine(_dir, "projects", "Отношения"), "Отношения", game.Install);
        var built = TalkEdits.Build(game, project, null, [level]).SingleOrDefault();
        var inGame = built == null ? null : CharacterRoles.Parse(built.Data);
        bool all = inGame != null && PlayerTies.All.All(k => inGame.Role(k.Id) is { Relations.Count: 5 });
        bool none = TalkEdits.Build(game, project).All(b => !CharacterRoles.Parse(b.Data).Has(PlayerTies.FirstId));
        uint number = Eck.Core.Rules.RuleEdits.NumberOf(ogre);
        var file = Encoding.GetEncoding(1251).GetString(PlayFile.Write(game, new PlayOptions(As: number)));
        bool told = file.StartsWith("eck-play 1\n") && file.Contains($"\nas {number:x} locale 2\n") && file.Contains("\nrace 4 Огр\n") && file.Contains("\nsay leave B: ") && !file.Contains('?');
        Check("в копию игры: роли отношений в charroles.rdb, когда они у кого-то есть; файл вселения с телом, в котором начать", all && none && told,
            $"ролей {(inGame == null ? 0 : PlayerTies.All.Count(k => inGame.Has(k.Id)))}, без существ {(none ? "нет" : "ЕСТЬ")}; {file.Replace('\n', '|')[..Math.Min(file.Length, 260)]}");
        while (doc.Edits > edits && doc.CanUndo)
            doc.Undo();
        _window.Select(null);
        await Frames(3);
    }

    private void RfcCreatureOf(string? problem, out RfcCreature made)
    {
        if (problem != null)
            Note("существо из библиотеки", problem);
        made = _window.Document!.Creatures.Last();
    }
}
