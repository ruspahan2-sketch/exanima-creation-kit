using Avalonia.Input;
using Eck.Core.Items;
using Eck.Editor.Ui;

namespace Eck.Editor.App;

/// <summary>
/// The console of the bottom window (0.9.24): a command of eck runs and its output comes into the editor; {проект} is
/// filled in and a change of the project's items is read again at once; ↑ brings the last command back; an unknown
/// command and an unclosed quote are told; clear empties the output.
/// </summary>
public sealed partial class SelfTest
{
    private async Task ConsoleChecks()
    {
        if (_window.ConsoleView is not { } console || _window.Project is not { } project)
        {
            Check("консоль внизу", false, "нет консоли или проекта");
            return;
        }
        _window.ShowConsole();
        await Frames(2);
        async Task<int> Run(string line)
        {
            var task = console.Run(line);
            int code = await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(60))) == task ? task.Result : -2;
            await Frames(2);
            return code;
        }
        static string Tail(string text) => text.Length > 300 ? "…" + text[^300..] : text;

        // 1. a command of eck: its output in the editor
        int code = await Run("items show 12");
        string output = console.Output;
        Check("консоль: «items show 12» — вывод командной строки eck в редакторе", code == 0 && output.Contains("12: Falchion") && output.Contains("готово (код 0"),
            $"код {code}; {Tail(output).Replace('\n', ' ')}");

        // 2. {проект} filled in; the library's items show the change at once
        _window.ShowItems();
        await Until(() => _window.ItemRows.Count > 0, 30);
        _window.ShowConsole();
        const string set = "eck items set {проект} 1085 name \"Console Sword\"";
        code = await Run(set);
        var saved = ItemEdits.Load(project);
        bool listed = _window.ItemRows.Any(r => r.Entry.Id == 1085 && r.Own == "Console Sword");
        Check("консоль: {проект} подставлен; название предмета — в проекте и сразу в списке редактора", code == 0 && saved.TitleOf(1085) == "Console Sword" && listed,
            $"код {code}; в файле «{saved.TitleOf(1085)}»; в списке {listed}");
        await WindowShot("window_console.png");

        // 3. ↑ — the last command
        console.Input.Text = "";
        console.Input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Up, Source = console.Input });
        Check("консоль: ↑ возвращает прошлую команду", console.Input.Text == set, $"в строке «{console.Input.Text}»");

        // 4. errors are told: an unknown command (code 1), an unclosed quote (not run)
        int unknown = await Run("frobnicate");
        int quote = await Run("items show \"12");
        output = console.Output;
        Check("консоль: неизвестная команда и незакрытая кавычка — с причиной", unknown == 1 && output.Contains("Неизвестная команда") && quote == -1 &&
                                                                         output.Contains("кавычка не закрыта"),
            $"коды {unknown}, {quote}; {Tail(output).Replace('\n', ' ')}");

        // 5. clear
        await Run("clear");
        Check("консоль: clear очищает вывод", console.Output.Length == 0, $"{console.Output.Length} знаков");
        console.Input.Text = "";
    }
}
