using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Eck.Core.Levels;
using Eck.Core.Projects;

namespace Eck.Editor.Ui;

/// <summary>
/// «Собрать скрипт из блоков» (ТЗ §11 «Скриптовая логика», §15 «новые типы узлов»): a trigger's script as a chain of
/// blocks — actions (one statement of the game's language each) and conditions that guard the next action. The kit's
/// block types know the statements the game's levels use (themes of talk, memories, saving) and a few more of the
/// game's functions; plugins add their own types (API 3). The text is checked (<see cref="ScriptCheck"/>) and goes into
/// the trigger as one edit. The game runs the script itself — the kit does not. With a project open, the chain is
/// kept in the project's script library under a name and taken from it (<see cref="ProjectScripts"/>, 0.9.37).
/// </summary>
public sealed class ScriptBlocksWindow : Window
{
    private readonly IReadOnlyList<ScriptBlockType> _types;
    private readonly List<ScriptBlock> _blocks;
    private readonly List<ScriptBlockType> _extra;
    private readonly Action<string> _apply;
    private readonly EckProject? _project;
    private readonly ComboBox _library = new() { MinWidth = 220 };
    private readonly TextBox _libraryName = new() { MinWidth = 200, PlaceholderText = "имя скрипта" };
    private readonly TextBlock _libraryState = Ui.Text("", 12, Ui.Dim);
    private readonly StackPanel _chain = new() { Spacing = 6 };
    private readonly TextBox _preview = new()
    {
        IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MinHeight = 44, FontFamily = new FontFamily("Consolas, monospace"),
    };
    private readonly StackPanel _problems = new() { Spacing = 2 };
    private readonly Button _applyButton;
    private readonly TextBlock _state = Ui.Text("", 12, Ui.Dim);
    private ScriptBuild _build = new("", []);

    public ScriptBlocksWindow(string trigger, string script, IEnumerable<ScriptBlockType> pluginTypes, Action<string> apply, EckProject? project = null)
    {
        var extra = pluginTypes.ToList();
        _extra = extra;
        _types = ScriptBlocks.BuiltIn.Concat(extra).ToList();
        _blocks = ScriptBlocks.Split(script, extra);
        _apply = apply;
        _project = project;
        Title = $"Скрипт триггера «{trigger}» из блоков";
        Width = 1080;
        Height = 720;
        MinWidth = 760;
        MinHeight = 460;
        Background = Ui.PanelBack;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var intro = Ui.Text("Скрипт — операторы языка игры по порядку. Блок-действие — один оператор; блок-условие охраняет следующее действие " +
                            "(«?условие: действие;»). Слева — какие блоки бывают (наведите — что делает), в середине — ваш скрипт, внизу — его текст " +
                            "и проверка. «Вставить в триггер» заменяет скрипт одной правкой (Ctrl + Z вернёт). Выполняет скрипт игра; что проверено " +
                            "в игре — подписано у каждого блока.", 12, Ui.Dim);
        intro.TextWrapping = TextWrapping.Wrap;

        // the kinds of blocks
        var palette = new StackPanel { Spacing = 3, Margin = new Thickness(0, 0, 12, 0) };
        void Group(string title, IEnumerable<ScriptBlockType> types)
        {
            var list = types.ToList();
            if (list.Count == 0)
                return;
            palette.Children.Add(Ui.Text(title, 12, Ui.Accent, FontWeight.SemiBold));
            foreach (var type in list)
            {
                var button = Ui.Button("+ " + type.Title, () => Add(type), $"{type.Help}\nПроверено: {type.Status}" + (type.Source != null ? $"\nИз плагина «{type.Source}»" : ""));
                button.HorizontalAlignment = HorizontalAlignment.Stretch;
                button.HorizontalContentAlignment = HorizontalAlignment.Left;
                palette.Children.Add(button);
            }
        }
        Group("Действия", ScriptBlocks.BuiltIn.Where(t => !t.IsCondition));
        Group("Условия (охраняют следующее действие)", ScriptBlocks.BuiltIn.Where(t => t.IsCondition));
        foreach (var bySource in extra.GroupBy(t => t.Source ?? "плагин"))
            Group($"Из плагина «{bySource.Key}»", bySource);
        var left = new Border
        {
            Width = 270, Padding = new Thickness(8), Background = Ui.BarBack,
            Child = new ScrollViewer { Content = palette },
        };

        _applyButton = Ui.Button("Вставить в триггер", Apply, "Заменить скрипт триггера этим текстом (одна правка)");
        var close = Ui.Button("Закрыть", Close);
        var buttons = Ui.Row(_applyButton, close);
        foreach (var c in buttons.Children)
            c.Margin = new Thickness(0, 4, 8, 0);
        var bottom = new Border
        {
            Background = Ui.BarBack, Padding = new Thickness(10, 8),
            Child = Ui.Column(4, Ui.Text("Что получится (текст скрипта):", 12, Ui.Accent), _preview, _problems, buttons, _state, LibraryRow(), _libraryState),
        };

        var root = new DockPanel();
        var head = new Border { Padding = new Thickness(10, 8), Child = intro };
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        DockPanel.SetDock(left, Dock.Left);
        root.Children.Add(head);
        root.Children.Add(bottom);
        root.Children.Add(left);
        root.Children.Add(new ScrollViewer { Content = new Border { Padding = new Thickness(10, 6), Child = _chain } });
        Content = root;
        ShowChain();
    }

    // ---------------------------------------------------------------- for checks and the editor

    public IReadOnlyList<ScriptBlockType> Types => _types;
    public IReadOnlyList<ScriptBlock> Blocks => _blocks;
    public string ScriptText => _build.Script;
    public IReadOnlyList<ScriptProblem> Problems => _build.Problems;
    public bool CanApply => _applyButton.IsEnabled;
    public string StateText => _state.Text ?? "";
    public string LibraryStateText => _libraryState.Text ?? "";

    /// <summary>The names in the project's script library (none without a project).</summary>
    public IReadOnlyList<string> LibraryNames => _project == null ? [] : ProjectScripts.List(_project).Select(s => s.Name).ToList();

    /// <summary>Keeps the chain's text in the project's library as <paramref name="name"/>; false when it cannot.</summary>
    public bool SaveToLibrary(string name)
    {
        Rebuild();
        if (_project == null)
            return Say("Проект не открыт: скрипты хранятся в проекте (Файл → Открыть проект).", Ui.Bad);
        if (_build.HasErrors)
            return Say("Сначала исправьте ошибки (красным) — в библиотеку скрипт с ошибкой не сохраняется.", Ui.Bad);
        bool existed = ProjectScripts.Find(_project, name) != null;
        try
        {
            var s = ProjectScripts.Save(_project, name.Trim(), _build.Script);
            FillLibrary(s.Name);
            return Say($"Скрипт «{s.Name}» {(existed ? "заменён" : "сохранён")} в проекте (scripts\\{s.Name}.txt). " + UsesText(s.Text), Ui.Good);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return Say("Не сохранён: " + ex.Message, Ui.Bad);
        }
    }

    /// <summary>The chain becomes the library script <paramref name="name"/> (the trigger changes only on «Вставить»).</summary>
    public bool TakeFromLibrary(string name)
    {
        if (_project == null || ProjectScripts.Find(_project, name) is not { } s)
            return Say($"Скрипта «{name}» в проекте нет.", Ui.Bad);
        _blocks.Clear();
        _blocks.AddRange(ScriptBlocks.Split(s.Text, _extra));
        _libraryName.Text = s.Name;
        ShowChain();
        return Say($"Взят скрипт «{s.Name}» — «Вставить в триггер», чтобы поставить его в этот триггер. " + UsesText(s.Text), Ui.Good);
    }

    /// <summary>Adds a block of a type at the end.</summary>
    public ScriptBlock Add(ScriptBlockType type)
    {
        var block = new ScriptBlock(type);
        _blocks.Add(block);
        ShowChain();
        return block;
    }

    /// <summary>Moves a block one place up (−1) or down (+1).</summary>
    public void Move(int index, int by)
    {
        int to = index + by;
        if (index < 0 || index >= _blocks.Count || to < 0 || to >= _blocks.Count)
            return;
        (_blocks[index], _blocks[to]) = (_blocks[to], _blocks[index]);
        ShowChain();
    }

    public void Remove(int index)
    {
        if (index < 0 || index >= _blocks.Count)
            return;
        _blocks.RemoveAt(index);
        ShowChain();
    }

    /// <summary>Sets a parameter's value (as typing it would) and shows the chain again.</summary>
    public void SetValue(int index, string name, string value)
    {
        if (index < 0 || index >= _blocks.Count)
            return;
        _blocks[index].Values[name] = value;
        ShowChain();
    }

    /// <summary>Puts the text into the trigger (when it has no errors).</summary>
    public void Apply()
    {
        Rebuild();
        if (_build.HasErrors)
        {
            _state.Text = "Сначала исправьте ошибки (красным).";
            _state.Foreground = Ui.Bad;
            return;
        }
        _apply(_build.Script);
        _state.Text = _build.Script.Length == 0 ? "Скрипт триггера очищен." : "Скрипт вставлен в триггер. Ctrl + Z в редакторе вернёт прежний.";
        _state.Foreground = Ui.Good;
    }

    // ---------------------------------------------------------------- the project's library

    private Control LibraryRow()
    {
        var take = Ui.Button("Взять в блоки", () =>
        {
            if (_library.SelectedItem is string name)
                TakeFromLibrary(name);
        }, "Заменить блоки этим скриптом проекта (триггер меняется только по «Вставить в триггер»)");
        var save = Ui.Button("Сохранить в проект", () => SaveToLibrary(_libraryName.Text ?? ""),
            "Сохранить текст блоков в проект под этим именем (папка scripts): потом его можно взять в другой триггер");
        var row = Ui.Row(Ui.Text("Скрипты проекта:", 12, Ui.Accent), _library, take, Ui.Text("Имя:", 12), _libraryName, save);
        foreach (var c in row.Children)
        {
            c.Margin = new Thickness(0, 6, 8, 0);
            c.VerticalAlignment = VerticalAlignment.Center;
        }
        bool on = _project != null;
        _library.IsEnabled = take.IsEnabled = save.IsEnabled = _libraryName.IsEnabled = on;
        FillLibrary(null);
        if (!on)
            Say("Проект не открыт — хранить скрипты под именем можно в проекте (Файл → Открыть проект).", Ui.Dim);
        return row;
    }

    private void FillLibrary(string? chosen)
    {
        var names = LibraryNames.ToList();
        _library.ItemsSource = names;
        _library.SelectedIndex = chosen != null ? names.FindIndex(n => string.Equals(n, chosen, StringComparison.OrdinalIgnoreCase)) : names.Count > 0 ? 0 : -1;
        _library.PlaceholderText = names.Count == 0 ? "(пока нет)" : null;
    }

    private string UsesText(string text)
    {
        if (_project == null)
            return "";
        var uses = ProjectScripts.Uses(_project, text);
        return uses.Count == 0
            ? "В сохранённых уровнях проекта этот текст пока не стоит."
            : $"Стоит в сохранённых уровнях проекта: {string.Join(", ", uses.Take(6).Select(u => $"{u.Level} «{u.Trigger}»"))}" + (uses.Count > 6 ? $" и ещё {uses.Count - 6}." : ".");
    }

    private bool Say(string text, IBrush colour)
    {
        _libraryState.Text = text;
        _libraryState.Foreground = colour;
        _libraryState.TextWrapping = TextWrapping.Wrap;
        return ReferenceEquals(colour, Ui.Good);
    }

    // ---------------------------------------------------------------- drawing

    private void ShowChain()
    {
        _chain.Children.Clear();
        if (_blocks.Count == 0)
            _chain.Children.Add(Ui.Text("Блоков нет: добавьте слева. Пустой скрипт — триггер ничего не делает.", 13, Ui.Dim));
        for (int i = 0; i < _blocks.Count; i++)
            _chain.Children.Add(Card(i));
        Rebuild();
    }

    private Control Card(int index)
    {
        var block = _blocks[index];
        var type = block.Type;
        bool guards = type.IsCondition;
        bool guarded = !guards && index > 0 && _blocks[index - 1].Type.IsCondition;
        var head = Ui.Row(
            Ui.Text($"{index + 1}. {type.Title}", 13, guards ? Ui.Accent : Ui.Fore, FontWeight.SemiBold),
            Ui.Text(guards ? "  условие — для следующего действия" : "", 12, Ui.Dim),
            Ui.Text(type.Source != null ? $"  · плагин «{type.Source}»" : "", 12, Ui.Dim));
        var up = Ui.Button("Выше", () => Move(index, -1), "Поднять блок на место выше");
        var down = Ui.Button("Ниже", () => Move(index, 1), "Опустить блок на место ниже");
        var remove = Ui.Button("Убрать", () => Remove(index), "Убрать блок из скрипта");
        up.IsEnabled = index > 0;
        down.IsEnabled = index < _blocks.Count - 1;
        var tools = Ui.Row(up, down, remove);
        foreach (var c in tools.Children)
            c.Margin = new Thickness(4, 0, 0, 0);
        var top = new DockPanel();
        DockPanel.SetDock(tools, Dock.Right);
        top.Children.Add(tools);
        top.Children.Add(head);

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 4, 0, 0) };
        int row = 0;
        foreach (var p in type.Params)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var label = Ui.Text(p.Title, 12, Ui.Dim);
            label.VerticalAlignment = VerticalAlignment.Center;
            label.Margin = new Thickness(0, 2, 10, 2);
            Control field;
            var current = block.Values.GetValueOrDefault(p.Name) ?? p.Default;
            if (p.Kind == ScriptParamKind.Choice && p.Choices != null)
            {
                var combo = new ComboBox { ItemsSource = p.Choices, SelectedItem = p.Choices.FirstOrDefault(c => c == current) ?? p.Choices[0], MinWidth = 260, Tag = $"{index}:{p.Name}" };
                combo.SelectionChanged += (_, _) =>
                {
                    if (combo.SelectedItem is string s && block.Values.GetValueOrDefault(p.Name) != s)
                    {
                        block.Values[p.Name] = s;
                        Rebuild();
                    }
                };
                field = combo;
            }
            else
            {
                var box = new TextBox { Text = current, MinWidth = 260, Tag = $"{index}:{p.Name}", PlaceholderText = p.Help };
                if (p.Kind == ScriptParamKind.Raw)
                    box.FontFamily = new FontFamily("Consolas, monospace");
                box.TextChanged += (_, _) =>
                {
                    if (block.Values.GetValueOrDefault(p.Name) != box.Text)
                    {
                        block.Values[p.Name] = box.Text ?? "";
                        Rebuild();
                    }
                };
                field = box;
            }
            if (p.Help != null)
                ToolTip.SetTip(field, p.Help);
            field.Margin = new Thickness(0, 2);
            field.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetRow(label, row);
            Grid.SetRow(field, row);
            Grid.SetColumn(field, 1);
            grid.Children.Add(label);
            grid.Children.Add(field);
            row++;
        }
        var help = Ui.Text($"{type.Help} Проверено: {type.Status}.", 11, Ui.Dim);
        help.TextWrapping = TextWrapping.Wrap;
        help.Margin = new Thickness(0, 4, 0, 0);
        return new Border
        {
            Background = guards ? new SolidColorBrush(Color.FromArgb(0x30, 0xE8, 0xA8, 0x4A)) : Ui.BarBack,
            BorderBrush = guards ? Ui.Accent : new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(guards ? 0 : 1, 1, 1, 1),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(10, 6),
            Margin = new Thickness(guarded ? 28 : 0, 0, 0, 0),
            Child = Ui.Column(0, top, grid, help),
        };
    }

    private void Rebuild()
    {
        _build = ScriptBlocks.Build(_blocks);
        _preview.Text = _build.Script.Length > 0 ? _build.Script : "(пусто)";
        _problems.Children.Clear();
        foreach (var p in _build.Problems)
        {
            var line = Ui.Text((p.Level == ScriptProblemLevel.Error ? "Ошибка: " : "Внимание: ") + p.Text, 12,
                               p.Level == ScriptProblemLevel.Error ? Ui.Bad : Ui.Accent);
            line.TextWrapping = TextWrapping.Wrap;
            _problems.Children.Add(line);
        }
        if (_build.Problems.Count == 0)
            _problems.Children.Add(Ui.Text($"Проверка: знаки, скобки и имена функций в порядке (операторов: {ScriptBlocks.Statements(_build.Script).Count}).", 12, Ui.Good));
        _applyButton.IsEnabled = !_build.HasErrors;
    }
}
