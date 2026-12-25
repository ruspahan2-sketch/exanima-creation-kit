using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Eck.Core.Abilities;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Core.Rules;
using Eck.Core.Talk;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>
/// «Кто он игроку» (0.9.55): foe, neutral, ally, companion — for the chosen creature or for all of them at once (<see cref="PlayerTies"/>). Its
/// colour is seen in the scene's list and, when it was chosen in the editor, as a ring under the creature. And «Играть за него»: the game begins
/// in its body.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>The colours of the game's bars over the heads (eck_play.c): one thing — one colour.</summary>
    public static Color TieColor(PlayerTie tie) => tie switch
    {
        PlayerTie.Enemy => Color.FromRgb(0xE8, 0x5C, 0x46),
        PlayerTie.Ally => Color.FromRgb(0x86, 0xD6, 0x6E),
        PlayerTie.Companion => Color.FromRgb(0x78, 0xB4, 0xF6),
        _ => Color.FromRgb(0xE2, 0xC6, 0x78),
    };

    private bool _showTies = true;

    /// <summary>What a creature is to the player: by the editor's word, else by its own roles; null — its roles do not read.</summary>
    public (PlayerTie Tie, bool Chosen)? TieOf(RfcCreature c)
    {
        if (_doc?.CharacterOf(c) is not { } record || CharacterRecord.Roles(record) is not { } list || GameRoles() is not { } roles)
            return null;
        var mine = PlayerTies.Of(list);
        return mine != PlayerTie.None ? (mine, true) : (PlayerTies.Natural(roles, list), false);
    }

    /// <summary>The square before a creature in the scene's list.</summary>
    private IBrush? TieMark(LevelView.CreatureMarker marker) => marker.Record is { } c && TieOf(c) is { } t ? new SolidColorBrush(TieColor(t.Tie)) : null;

    /// <summary>The creatures of the choice get a tie: one edit.</summary>
    public void SetTie(IReadOnlyList<RfcCreature> who, PlayerTie tie)
    {
        if (_doc is not { } doc || GameRoles() is not { } roles || PlayerTies.Find(tie) is not { } kind)
            return;
        var able = who.Where(c => TieOf(c) != null).ToList();
        if (able.Count == 0)
        {
            _status.Text = "Отношение не задать: записи этих существ не читаются.";
            return;
        }
        string of = able.Count == 1 ? $"«{NameOfRecord(able[0])}»" : $"{ObjectsText(able.Count)}";
        void All() => able.ForEach(c => doc.SetCharacter(c, PlayerTies.Give(roles, doc.CharacterOf(c)!, tie), $"{kind.Title}: {NameOfRecord(c)}"));
        if (able.Count == 1)
            All();
        else
            ManyEdits(doc, $"{kind.Title}: {of}", All);
        _status.Text = $"{of} — {kind.Title.ToLowerInvariant()}. {kind.Help} В игре — F5.";
    }

    /// <summary>«Кто он игроку» and «Играть за него» in the properties of one creature or of many.</summary>
    private void AddTieControls(IReadOnlyList<RfcCreature> who)
    {
        var ties = who.Select(TieOf).Where(t => t != null).Select(t => t!.Value).ToList();
        if (_doc == null || ties.Count == 0)
            return;
        _properties.Children.Add(Ui.Text(who.Count == 1 ? "Кто он игроку" : "Кто они игроку", 14, Ui.Accent, FontWeight.SemiBold));
        var row = new WrapPanel();
        PlayerTie? all = ties.Select(t => t.Tie).Distinct().Count() == 1 ? ties[0].Tie : null;
        foreach (var kind in PlayerTies.All)
        {
            var b = new ToggleButton
            {
                Content = Ui.Row(new Border { Width = 10, Height = 10, Background = new SolidColorBrush(TieColor(kind.Tie)), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center },
                    Ui.Text(kind.Title, 13)),
                IsChecked = all == kind.Tie, Tag = "tie-" + kind.Tie, Padding = new Thickness(8, 3), Margin = new Thickness(0, 0, 4, 4),
            };
            b.Classes.Add("flat");
            ToolTip.SetTip(b, kind.Help);
            b.Click += (_, _) => Later(() => SetTie(who, kind.Tie));
            row.Children.Add(b);
        }
        _properties.Children.Add(row);
        if (all is { } one && PlayerTies.Find(one) is { } now)
            _properties.Children.Add(Ui.Text(now.Help + (ties.All(t => t.Chosen) ? "" : " Так — по его роли в игре."), 12, Ui.Dim));
        if (who.Count == 1)
        {
            var play = Ui.Button("▶ Играть за него", () => PlayAs(who[0]),
                "Игра начнётся в этом уровне, и вы — сразу в его теле: ходите, бейте, применяйте его силы. B — вернуться в себя и вселиться в другого");
            play.Tag = "play-as";
            play.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
            play.Margin = new Thickness(0, 2, 0, 4);
            _properties.Children.Add(play);
        }
    }

    /// <summary>The menu of a creature's row in the scene's list.</summary>
    private ContextMenu CreatureMenu(LevelView.CreatureMarker marker)
    {
        var menu = new ContextMenu();
        if (marker.Record is not { } c || TieOf(c) is not { } now)
        {
            menu.Items.Add(new MenuItem { Header = "Показать", });
            ((MenuItem)menu.Items[0]!).Click += (_, _) => { SelectEntry(marker, fromList: false); _view.FrameSelection(); };
            return menu;
        }
        // the row of one of the many chosen speaks for all of them
        var who = SelectedRecords.OfType<RfcCreature>().ToList() is { Count: > 1 } many && many.Contains(c) ? many : [c];
        foreach (var kind in PlayerTies.All)
        {
            var item = Ui.Item((who.Count == 1 && now.Tie == kind.Tie ? "● " : "") + kind.Title, () => SetTie(who, kind.Tie));
            ToolTip.SetTip(item, kind.Help);
            menu.Items.Add(item);
        }
        menu.Items.Add(Ui.Separator());
        menu.Items.Add(Ui.Item("▶ Играть за него", () => PlayAs(c)));
        menu.Items.Add(Ui.Item("Показать", () => { SelectEntry(marker, fromList: false); _view.FrameSelection(); }));
        return menu;
    }

    /// <summary>F5 in the body of a creature of the open level.</summary>
    public void PlayAs(RfcCreature c)
    {
        if (_doc is not { } doc || doc.CharacterOf(c) == null)
            return;
        if (c.HasPose)
        {
            _status.Text = "Это лежащее тело: оно мертво, вселиться не в кого.";
            return;
        }
        // (one that shares its record with others gets its own, or the game would not know which of them is meant)
        if (TakeThing(AbilityField.Creature, new LevelThing(c, RuleEdits.NumberOf(c), NameOfRecord(c) ?? "", "")) is not { } who)
            return;
        PlayNow(LevelRef.Of(who).Id);
    }

    // ---------------------------------------------------------------- rings under the creatures

    /// <summary>A ring on the floor under everybody whose tie was chosen in the editor.</summary>
    private void DrawTies()
    {
        if (!_showTies || _level == null || _doc == null)
            return;
        foreach (var marker in _level.Markers)
        {
            if (marker.Record is not { } c || HiddenByGroup(marker) || c.HasPose || TieOf(c) is not { Chosen: true } t)
                continue;
            var k = TieColor(t.Tie);
            var colour = new Vector4(k.R / 255f, k.G / 255f, k.B / 255f, 0.95f);
            var at = c.Position + new Vector3(0, 2.5f, 0);
            float size = marker.Look is { } look && _game is { } game && Core.Characters.RaceTable.Load(game).TryGetValue(look.RaceId, out var race) ? Math.Clamp(race.Size, 0.8f, 2.2f) : 1;
            for (int line = 0; line < 4; line++)
            {
                float r = (38 + line * 0.9f) * size;
                const int segments = 40;
                for (int i = 0; i < segments; i++)
                {
                    float a = MathF.Tau * i / segments, b = MathF.Tau * (i + 1) / segments;
                    _world.Lines.Add((at + new Vector3(MathF.Cos(a) * r, 0, MathF.Sin(a) * r), at + new Vector3(MathF.Cos(b) * r, 0, MathF.Sin(b) * r), colour));
                }
            }
        }
    }

    private void SetTies(bool visible)
    {
        _showTies = visible;
        DrawMarks();
        _view.Redraw();
    }

    /// <summary>A creature moved or became another: its ring and the square in the list follow.</summary>
    private void SyncTie(LevelView.CreatureMarker marker)
    {
        if (marker.Record is not { } c || TieOf(c) is not { } t)
            return;
        if (t.Chosen || _world.Lines.Count > 0)
            DrawMarks();
        if (_rows.TryGetValue(marker, out var row) && (row.Mark as ISolidColorBrush)?.Color != TieColor(t.Tie))
        {
            row.Mark = TieMark(marker);
            RedrawRow(row);
        }
    }
}
