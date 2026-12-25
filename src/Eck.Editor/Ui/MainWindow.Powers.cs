using Avalonia;
using Avalonia.Controls;
using Eck.Editor.App;

namespace Eck.Editor.Ui;

public sealed partial class MainWindow
{
    private PowersWindow? _powers;

    /// <summary>The «Редакторы» menu: the game's systems edited outside the level view.</summary>
    private MenuItem EditorsMenu() => Ui.Menu("Редакторы",
        Ui.Hinted("Свои способности…", "§8", () => ShowAbilities()),
        Ui.Hinted("Свои движения…", "§12", () => ShowMotions()),
        Ui.Hinted("Тело героя и еда…", "§6", () => ShowBody()),
        Ui.Hinted("Деревья сил игры…", "§8", () => ShowPowers()),
        Ui.Hinted("Расы: скорость, здоровье, сила…", "§6", () => ShowRaces()),
        Ui.Hinted("ИИ существ…", "§9", () => ShowAi()),
        Ui.Hinted("Разговоры и реакции…", "§9", () => ShowTalks()),
        Ui.Hinted("Физика предметов…", "§10", () => ShowPhysics()),
        Ui.Hinted("Сеть (прототип)…", "§16", () => ShowNet()),
        new Separator(),
        Ui.Hinted("Свои события уровня…", "§11", () => ShowRules()),
        Ui.Hinted("События уровня…", "§11", () => ShowEvents()));

    /// <summary>Opens (or brings forward) the power-tree window; null when the game is not open.</summary>
    public PowersWindow? ShowPowers()
    {
        if (_game is not { } game)
        {
            _status.Text = "Игра не открыта — деревья сил читаются из её файлов.";
            return null;
        }
        if (_powers is { IsVisible: true })
        {
            _powers.Activate();
            return _powers;
        }
        _powers = new PowersWindow(game, () => _project, text => _status.Text = text, ProjectAbilities, key => ShowAbilities(key));
        if (Program.SelfTestDir != null)
        {
            _powers.WindowStartupLocation = WindowStartupLocation.Manual;
            _powers.Position = new PixelPoint(-20000, -20000);
            Ui.Quiet(_powers);
        }
        GameLook.Dress(_powers);
        _powers.Closed += (_, _) => _powers = null;
        _powers.Show(this);
        return _powers;
    }
}
