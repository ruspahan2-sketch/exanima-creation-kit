using Avalonia.Controls;

namespace Eck.Editor.Ui;

/// <summary>«Вид → Язык / Language» (0.9.60, the user's point 36): Russian or English, at once, with everything that is on the screen.</summary>
public sealed partial class MainWindow
{
    private MenuItem? _russianItem, _englishItem;
    private Button? _languageButton;

    /// <summary>The other language, in the corner: whoever cannot read the menu finds it.</summary>
    private Button LanguageButton()
    {
        _languageButton = Ui.Button(OtherLanguage, () => SetLanguage(!Tongue.English), "Язык редактора: русский / English");
        DockPanel.SetDock(_languageButton, Dock.Right);
        return _languageButton;
    }

    private static string OtherLanguage => Tongue.English ? "РУС" : "EN";

    private MenuItem LanguageMenu()
    {
        _russianItem = Ui.Check("Русский", !Tongue.English, _ => SetLanguage(english: false));
        _englishItem = Ui.Check("English", Tongue.English, _ => SetLanguage(english: true));
        return Ui.Menu("Язык / Language", _russianItem, _englishItem);
    }

    /// <summary>The language of the editor; the game started by F5 begins with it too, till another one is chosen in its own settings.</summary>
    public void SetLanguage(bool english)
    {
        if (_settings.English != english)
        {
            _settings.English = english;
            SaveSettings();
        }
        if (Tongue.English != english)
        {
            Tongue.Speak(english);
            // what the game's things are called comes from the lists: they are made again
            RefreshPalette(items: true, files: true);
            if (_level != null)
                FillLevelList(_level);
            _status.Text = english ? "Язык редактора — английский." : "Язык редактора — русский.";
        }
        if (_languageButton != null)
            _languageButton.Content = OtherLanguage;
        // (a press on the chosen one leaves it chosen)
        if (_russianItem != null && _englishItem != null)
            (_russianItem.IsChecked, _englishItem.IsChecked) = (!english, english);
    }
}
