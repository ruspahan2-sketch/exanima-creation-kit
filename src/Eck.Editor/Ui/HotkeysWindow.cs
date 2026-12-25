using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Eck.Editor.Ui;

/// <summary>
/// «Справка → Горячие клавиши» (ТЗ §4.2): every key of the editor in one table by groups, with a search. The table is
/// what the key handlers do (MainWindow.OnKeyDown, EditKey, SceneViewport navigation, the tools G/R/S, the walk and the
/// fly, the brush); a key added there is added here.
/// </summary>
public sealed class HotkeysWindow : Window
{
    /// <summary>Group, keys, what they do.</summary>
    public static readonly IReadOnlyList<(string Group, string Keys, string What)> Table =
    [
        ("Файл и игра", "Ctrl + S", "сохранить уровень или стартовую комнату в проект (файлы игры не меняются)"),
        ("Файл и игра", "Ctrl + N", "открыть стартовую комнату"),
        ("Файл и игра", "F5", "запустить игру в открытой сцене: персонаж сразу стоит на своём месте"),
        ("Файл и игра", "Ctrl + F5", "продолжить с последнего сохранения тестовой копии"),
        ("Файл и игра", "Alt + F5", "вся игра целиком: главное меню, новая игра, свои сохранения"),
        ("Файл и игра", "Shift + F5", "настройки запуска: где начать, весь экран, полоски здоровья, звук, папка копии"),
        ("Файл и игра", "Ctrl + F", "вкладка «Файлы»: все файлы игры, поиск"),

        ("Правка", "Ctrl + Z", "отменить"),
        ("Правка", "Ctrl + Shift + Z, Ctrl + Y", "вернуть отменённое"),
        ("Правка", "G", "двигать выбранное за мышью (X / Z — по оси, Y — по высоте, Ctrl — шагами)"),
        ("Правка", "R", "повернуть вокруг вертикали (Ctrl — по 15°)"),
        ("Правка", "S", "масштаб: от объекта — больше, к объекту — меньше (Ctrl — по 10 %; X / Y / Z — вдоль своей оси объекта)"),
        ("Правка", "Shift + D", "копия выбранного, сразу едет за мышью"),
        ("Правка", "Ctrl + E", "выбранное в Blender: модель с материалами"),
        ("Правка", "Ctrl + C, Ctrl + V", "копировать выбранное и вставить копию в тот же уровень"),
        ("Правка", "Del, X", "удалить выбранное"),
        ("Правка", "Enter, левая кнопка", "поставить (во время G, R, S)"),
        ("Правка", "Esc, правая кнопка", "вернуть как было (во время G, R, S); иначе — снять выбор"),
        ("Правка", "Ctrl (держать)", "шаг привязки: «Правка → Шаг с Ctrl» — 1–100 см, к узлам сетки"),
        ("Правка", "B", "кисть стен и пола: левая кнопка — пол, стены, проёмы; Ctrl — стереть; Esc — выключить"),
        ("Правка", "T", "кисть земли: холмы, трава, камни, вода, дыры — держать левую кнопку; Ctrl — наоборот; Esc — выключить"),
        ("Правка", "[ и ]", "кисть земли меньше и больше"),
        ("Правка", "P", "физика: хватать левой кнопкой вещи, мебель, существ — они сталкиваются и падают, как в игре"),
        ("Правка", "колесо (вещь в руке)", "выше и ниже; Shift + колесо — повернуть, Ctrl + колесо — наклонить"),

        ("Выбор", "левая кнопка", "выбрать объект (на пустом — снять выбор)"),
        ("Выбор", "Shift + щелчок", "добавить к выбранным или убрать"),
        ("Выбор", "потянуть от пола или пустого места", "рамка: выбрать всё внутри (с Shift — добавить)"),
        ("Выбор", "потянуть объект", "двигать его по полу"),

        ("Камера", "средняя кнопка", "вращать вид"),
        ("Камера", "Shift + средняя", "сдвигать вид"),
        ("Камера", "Ctrl + средняя, колесо, Num + / Num −", "ближе и дальше"),
        ("Камера", "Ctrl + колесо / Shift + колесо", "сдвиг в стороны / вверх-вниз"),
        ("Камера", "Alt + средняя (щелчок)", "центр вида — в точку под указателем"),
        ("Камера", "Num 0, Num 1", "камера персонажа, как в игре"),
        ("Камера", "Num 7 / Num 3 / Ctrl + Num 1", "вид сверху / справа / сзади; с Ctrl — с обратной стороны"),
        ("Камера", "Num 9", "вид с обратной стороны"),
        ("Камера", "Num 4, 6, 8, 2", "повернуть вид на 15° (с Ctrl — сдвинуть)"),
        ("Камера", "Num 5", "перспектива или ортография"),
        ("Камера", "Num .", "подлететь к выбранному"),
        ("Камера", "Home", "вся сцена"),
        ("Камера", "Shift + `", "прогулка: мышь — взгляд, W A S D — идти, Q / E — вниз / вверх, Shift — быстрее"),
        ("Камера", "правая кнопка (держать) + W A S D", "облёт: Q / E — вниз / вверх, Shift — быстрее, колесо — скорость"),

        ("В запущенной игре", "F5 / F9", "сохранить игру / вернуться к сохранению (не в игре вместе)"),
        ("В запущенной игре", "H", "полоски здоровья: показать и убрать"),
        ("В запущенной игре", "двойной щелчок по человеку", "заговорить с ним"),
        ("В запущенной игре", "N / M", "время медленнее, ещё медленнее, стоп / как обычно (с галочкой «Для проверки» в настройках запуска; вместе — у всех сразу)"),
        ("В запущенной игре", "B", "вселиться в того, на кого смотрит указатель; ещё раз — вернуться в себя (с галочкой «Для проверки»)"),

        ("Окна", "крестик окна", "закрыть окно редактора поверх вида; «Вид → Окна» — вернуть"),
        ("Окна", "Esc в поле ввода", "вернуть прежнее значение поля"),
        ("Окна", "Enter в поле ввода", "взять значение поля (место, поворот, свет, триггер)"),

        ("Сеть (прототип)", "W A S D, Shift, E, F", "«Игрок 1 — с клавиатуры»: идти, бежать, взаимодействие, удар"),
    ];

    private readonly StackPanel _rows = new() { Spacing = 1 };
    private readonly TextBox _search;
    private readonly List<string> _shown = new();

    public HotkeysWindow()
    {
        Title = "Горячие клавиши";
        Width = 860;
        Height = 760;
        MinWidth = 600;
        MinHeight = 400;
        Background = Ui.PanelBack;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _search = new TextBox { PlaceholderText = "Поиск: клавиша или действие", Margin = new Thickness(10, 8, 10, 4) };
        _search.TextChanged += (_, _) => Fill();
        var root = new DockPanel();
        DockPanel.SetDock(_search, Dock.Top);
        root.Children.Add(_search);
        var note = Ui.Text("Управление — как в Блендере. Клавиши правки работают, когда указатель над 3D-видом или список сцены в фокусе.", 12, Ui.Dim);
        note.TextWrapping = TextWrapping.Wrap;
        note.Margin = new Thickness(10, 4, 10, 8);
        DockPanel.SetDock(note, Dock.Bottom);
        root.Children.Add(note);
        root.Children.Add(new ScrollViewer { Content = new Border { Padding = new Thickness(10, 0), Child = _rows } });
        Content = root;
        Fill();
    }

    /// <summary>The rows shown now ("keys | what").</summary>
    public IReadOnlyList<string> Shown => _shown;

    public void Search(string text) => _search.Text = text;

    private void Fill()
    {
        _rows.Children.Clear();
        _shown.Clear();
        var word = _search.Text?.Trim() ?? "";
        foreach (var group in Table.Where(r => word.Length == 0 || SearchList.Heard(r.Keys).Contains(word, StringComparison.CurrentCultureIgnoreCase) ||
                                               SearchList.Heard(r.What).Contains(word, StringComparison.CurrentCultureIgnoreCase)).GroupBy(r => r.Group))
        {
            var title = Ui.Text(group.Key, 14, Ui.Accent, FontWeight.SemiBold);
            title.Margin = new Thickness(0, 8, 0, 2);
            _rows.Children.Add(title);
            foreach (var (_, keys, what) in group)
            {
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("280,*") };
                var k = Ui.Text(keys, 12, Ui.Fore, FontWeight.SemiBold);
                k.TextWrapping = TextWrapping.Wrap;
                k.Margin = new Thickness(8, 2);
                var w = Ui.Text(what, 12);
                w.TextWrapping = TextWrapping.Wrap;
                w.Margin = new Thickness(4, 2);
                w.VerticalAlignment = VerticalAlignment.Top;
                Grid.SetColumn(w, 1);
                grid.Children.Add(k);
                grid.Children.Add(w);
                _rows.Children.Add(grid);
                _shown.Add($"{keys} | {what}");
            }
        }
        if (_shown.Count == 0)
            _rows.Children.Add(Ui.Text("Ничего не найдено.", 12, Ui.Dim));
    }
}
