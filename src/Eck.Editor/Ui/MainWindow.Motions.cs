using Avalonia;
using Avalonia.Controls;
using Eck.Core.Abilities;
using Eck.Core.Motions;
using Eck.Core.Projects;
using Eck.Editor.App;

namespace Eck.Editor.Ui;

/// <summary>«Свои движения» (0.9.63): their window, and what the blocks that play them ask for.</summary>
public sealed partial class MainWindow
{
    private MotionWindow? _motionWindow;

    /// <summary>Opens (or brings forward) the window of the project's movements, at one when its number is given; null when the game is not open.</summary>
    public MotionWindow? ShowMotions(uint? id = null)
    {
        if (_game is not { } game)
        {
            _status.Text = "Игра не открыта — движения подгоняются под тело из её файлов.";
            return null;
        }
        if (_motionWindow is not { IsVisible: true })
        {
            _motionWindow = new MotionWindow(MotionImport.Body(game), () => _project, EnsureProject, new MotionWindowLinks(MotionsChanged, MotionUsers, l => ShowAbilities()?.NewTechnique(l),
                async () => await FindBlender() != null));
            if (Program.SelfTestDir != null)
            {
                _motionWindow.WindowStartupLocation = WindowStartupLocation.Manual;
                _motionWindow.Position = new PixelPoint(-20000, -20000);
            }
            Ui.Quiet(_motionWindow);
            _motionWindow.Closed += (_, _) => _motionWindow = null;
            _motionWindow.Show(this);
        }
        else
            _motionWindow.Activate();
        if (id is { } one)
            _motionWindow.Choose(one);
        return _motionWindow;
    }

    /// <summary>A movement was written or is gone: the blocks that play it are shown by its name.</summary>
    private void MotionsChanged()
    {
        _projectAbilities = null;
        _abilityWindow?.MotionsChanged();
        // (the events of the open level may have been written with the new name)
        RulesChangeLevel();
    }

    private string MotionUsers(uint id) => _project is { } p ? string.Join(", ", MotionEdits.Users(p, id)) : "";

    /// <summary>What the field «Движение» of a block needs.</summary>
    private MotionLinks MotionField() => new(() => _project is { } p ? MotionEdits.Load(p) : [], async file =>
    {
        // the window of movements takes it: there the user sees at once what came of the file
        if (ShowMotions() is not { } w)
            return null;
        return file == null ? null : (await w.Add(file))?.Motion;
    }, id => ShowMotions(id));
}
