using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Eck.Core.Playtest;

namespace Eck.Editor.Ui;

/// <summary>How a game together is begun from the window.</summary>
public enum TogetherWay
{
    /// <summary>Two games on this computer: the host and a guest side by side.</summary>
    Both,
    Host,
    Guest,
}

/// <summary>What the window of the game together asks of the main one.</summary>
/// <param name="Name">The player's name and what keeps it.</param>
/// <param name="Address">The host a guest came to last.</param>
/// <param name="Begin">Builds the copies and starts them; what goes on is told by the second one; the answer — why it did not come to that, null when it did.</param>
/// <param name="Where">The place F5 would begin in, in words: «в стартовой комнате».</param>
/// <param name="Arena">Whether it begins on the game's arena instead, and what keeps that.</param>
public sealed record TogetherLinks(Func<string> Name, Action<string> SetName, Func<string> Address, Action<string> SetAddress, Func<TogetherWay, Action<string>, Task<string?>> Begin, Func<string?> Where,
    Func<bool> Arena, Action<bool> SetArena);

/// <summary>
/// «Играть вместе» (0.9.66, spec §16): the kit's own network. Two games on this computer to try it alone; a game of one's own for friends; a friend's game. Everything else — what level, what
/// character — is as F5 has it.
/// </summary>
public sealed class TogetherWindow : Window
{
    private readonly TogetherLinks _links;
    private readonly TextBox _name, _address;
    private readonly TextBlock _state = Ui.Text("", 13);
    private readonly RadioButton _scene = new() { GroupName = "together-place", Tag = "together-scene" }, _arena = new() { GroupName = "together-place", Tag = "together-arena" };
    private readonly StackPanel _addresses = new() { Spacing = 3 };
    private readonly List<Button> _starts = [];
    private bool _busy;

    public TogetherWindow(TogetherLinks links)
    {
        _links = links;
        Title = "Играть вместе";
        Width = 760;
        Height = 760;
        MinWidth = 600;
        MinHeight = 480;

        _name = new TextBox { Text = links.Name(), MaxLength = TogetherFile.NameMax, Width = 260, HorizontalAlignment = HorizontalAlignment.Left, Tag = "together-name" };
        ToolTip.SetTip(_name, "Это имя друзья увидят над вашим персонажем");
        _name.LostFocus += (_, _) => TakeName();
        _address = new TextBox { Text = links.Address(), PlaceholderText = "192.168.1.5", Width = 260, HorizontalAlignment = HorizontalAlignment.Left, Tag = "together-address" };
        ToolTip.SetTip(_address, "Адрес хозяина: он виден у него в этом же окне. С портом — через двоеточие");

        Button Start(string text, TogetherWay way, string tip, string tag)
        {
            var b = Ui.Button(text, () => _ = Begin(way), tip);
            b.Tag = tag;
            _starts.Add(b);
            return b;
        }

        _arena.Content = "На арене игры: проверить навыки и удары друг на друге";
        ToolTip.SetTip(_arena, "Песок, стены и никого, кроме игроков: ничто не мешает пробовать способности. Друзьям нужно выбрать то же самое");
        (links.Arena() ? _arena : _scene).IsChecked = true;
        _arena.IsCheckedChanged += (_, _) => links.SetArena(_arena.IsChecked == true);

        var name = Line(Ui.Text("Ваше имя", 13), _name);
        var alone = Start("Две игры на этом компьютере", TogetherWay.Both, "Хозяин и гость в двух окнах рядом: проверить уровень вдвоём, пока никого нет", "together-both");
        alone.FontWeight = FontWeight.SemiBold;
        var host = Start("Создать игру", TogetherWay.Host, "Ваша игра — главная: её существа, её события. Друзья приходят к вам", "together-host");
        var join = Start("Войти к другу", TogetherWay.Guest, "Прийти в игру друга по его адресу", "together-join");

        Content = new ScrollViewer
        {
            Content = new Border
            {
                Padding = new Thickness(18, 14),
                Child = Ui.Column(12,
                    Ui.Text("Играть вместе", 18, Ui.Accent, FontWeight.SemiBold),
                    Ui.Text("До четырёх игроков в одном уровне: каждый видит других, вместе бьётесь с одними и теми же врагами. Своя сеть комплекта, без Steam.", 13),
                    name,
                    Ui.Title("Где играть"),
                    Ui.Column(4, _scene, _arena),
                    Ui.Title("Попробовать одному"),
                    Ui.Text("Откроются два окна игры: слева вы хозяин, справа — гость. Управляете тем, на которое нажали мышью.", 13, Ui.Dim),
                    alone,
                    Ui.Title("С друзьями"),
                    Ui.Text("У всех должен быть этот комплект, один и тот же проект (передайте другу его папку) и одно и то же «Где играть».", 13, Ui.Dim),
                    host,
                    Ui.Text("Друзьям скажите адрес вашего компьютера:", 13, Ui.Dim),
                    _addresses,
                    Line(join, _address),
                    _state,
                    Ui.Title("Как это устроено"),
                    Ui.Text("• Существ и события ведёт игра хозяина; он вышел — у гостей уровень живёт дальше сам.\n" +
                            "• Насовсем никто не гибнет: упавший встаёт через десять секунд, а с другом рядом — с четвертью здоровья.\n" +
                            "• Меню (Esc) никого не останавливает: игра идёт у всех.\n" +
                            "• Вещи, двери, рычаги и сундуки общие: что сделал один, видят все. Выход в другой уровень уводит всех.\n" +
                            "• Время тоже общее: «Адреналин» и другие способности, которые его замедляют, замедляют игру у всех, кто рядом.\n" +
                            "• Первый раз Windows спросит, пускать ли игру в сеть: разрешите для частных сетей. Через интернет — по общей сети вроде Radmin VPN или с открытым портом " +
                            $"{TogetherFile.DefaultPort} (TCP и UDP).", 13, Ui.Dim)),
            },
        };
        Refresh();
        Activated += (_, _) => Refresh();
    }

    private static StackPanel Line(params Control[] parts)
    {
        var line = Ui.Row(parts);
        line.Spacing = 8;
        foreach (var p in parts)
            p.VerticalAlignment = VerticalAlignment.Center;
        return line;
    }

    // ---------------------------------------------------------------- for the self-test

    public string StateText => _state.Text ?? "";
    public TextBox NameBox => _name;
    public TextBox AddressBox => _address;

    /// <summary>Where the game would begin, and the addresses of this computer, as they are now.</summary>
    public void Refresh()
    {
        _scene.Content = _links.Where() is { } where ? $"Там же, где по F5: {where}" : "Сначала нужна игра: без неё играть не во что.";
        _addresses.Children.Clear();
        var mine = TogetherFile.Addresses();
        foreach (var a in mine.Take(4))
        {
            var row = Line(Ui.Text(a.Address, 14, a.Near ? Ui.Accent : Ui.Dim, FontWeight.SemiBold), Ui.Text(a.Card, 12, Ui.Dim),
                Ui.Button("Скопировать", () => _ = Copy(a.Address), "Адрес — в буфер обмена, чтобы послать другу"));
            _addresses.Children.Add(row);
        }
        if (mine.Count == 0)
            _addresses.Children.Add(Ui.Text("Сети нет: играть можно только на этом компьютере.", 13, Ui.Bad));
    }

    private async Task Copy(string address)
    {
        if (Clipboard is { } board)
            await board.SetTextAsync(address);
        Say($"Адрес {address} скопирован.");
    }

    private void Say(string text, bool bad = false)
    {
        _state.Text = text;
        _state.Foreground = bad ? Ui.Bad : Brushes.White;
    }

    /// <summary>The name is kept as it is written; one the game's font cannot write is told of at once.</summary>
    private bool TakeName()
    {
        var name = (_name.Text ?? "").Trim();
        if (name.Length == 0)
            _name.Text = name = TogetherFile.DefaultName;
        if (TogetherFile.NameProblem(name) is { } bad)
        {
            Say($"Имя: {bad}.", bad: true);
            return false;
        }
        _links.SetName(name);
        return true;
    }

    public async Task Begin(TogetherWay way)
    {
        if (_busy || !TakeName())
            return;
        if (way == TogetherWay.Guest)
        {
            var text = (_address.Text ?? "").Trim();
            if (TogetherFile.Parse(text) == null)
            {
                Say(text.Length == 0 ? "Впишите адрес хозяина: он виден у него в этом окне." : $"«{text}» — не адрес. Нужен вроде 192.168.1.5.", bad: true);
                _address.Focus();
                return;
            }
            _links.SetAddress(text);
        }
        _busy = true;
        foreach (var b in _starts)
            b.IsEnabled = false;
        try
        {
            if (await _links.Begin(way, t => Say(t)) is { } problem)
                Say("Не запущено: " + problem, bad: true);
        }
        finally
        {
            _busy = false;
            foreach (var b in _starts)
                b.IsEnabled = true;
        }
    }
}
