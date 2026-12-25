using Avalonia;
using Avalonia.Controls;
using Eck.Editor.App;

namespace Eck.Editor.Ui;

/// <summary>«Редакторы → Сеть (прототип)…» (ТЗ §16): the network prototype and the open level's network description.</summary>
public sealed partial class MainWindow
{
    private NetWindow? _netWindow;

    public NetWindow ShowNet()
    {
        if (_netWindow is { IsVisible: true })
        {
            _netWindow.ShowManifest();
            _netWindow.Activate();
            return _netWindow;
        }
        _netWindow = new NetWindow(() => (_doc, _globals), EnsureProject, text => _status.Text = text);
        if (Program.SelfTestDir != null)
        {
            _netWindow.WindowStartupLocation = WindowStartupLocation.Manual;
            _netWindow.Position = new PixelPoint(-20000, -20000);
            Ui.Quiet(_netWindow);
        }
        GameLook.Dress(_netWindow);
        _netWindow.Closed += (_, _) => _netWindow = null;
        _netWindow.Show(this);
        return _netWindow;
    }
}
