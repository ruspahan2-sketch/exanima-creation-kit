using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using Eck.Core.Language;
using Eck.Core.Projects;
using Eck.Editor.Ui;

namespace Eck.Editor.App;

/// <summary>
/// The interface in English (0.9.60, the user's point 36): everything on the screen changes at once and back, the windows opened after it speak it too. What is
/// left Russian goes to <c>language_left.txt</c>: a text the table does not have.
/// </summary>
public sealed partial class SelfTest
{
    private readonly SortedDictionary<string, SortedSet<string>> _left = new(StringComparer.Ordinal);

    /// <summary>
    /// The words that may be Russian in an English interface: the names of the languages, and what has a name of its own — the projects and the mod of the
    /// self-test («Проверка языка», «Самопроверка»), as the user's have.
    /// </summary>
    private static bool MayStay(string s) => s is "Русский" or "РУС" or "Язык / Language" || s.Contains("ПРОЧТИ.txt") ||
        !Tongue.HasRussian(s.Replace("Проверка языка", "").Replace("Самопроверка", ""));

    private static IEnumerable<string> TextsOf(Visual root) =>
        root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Text is { Length: > 0 }).Select(t => t.Text!);

    private int LeftIn(string where, Visual root)
    {
        var left = TextsOf(root).Where(t => Tongue.HasRussian(t) && !MayStay(t)).ToList();
        if (root is Window { Title: { } title } && Tongue.HasRussian(title) && !MayStay(title))
            left.Add(title);
        foreach (var t in left)
            (_left.TryGetValue(where, out var set) ? set : _left[where] = new(StringComparer.Ordinal)).Add(t.Replace("\n", " ⏎ "));
        return left.Count;
    }

    private async Task LanguageChecks()
    {
        _window.UseProject(EckProject.Create(Path.Combine(_dir, "projects", "Проверка языка"), "Проверка языка", _window.Game!.Install));
        _window.NewStartRoom();
        await WaitLevel(120);
        await Until(() => (_window.Builder?.Pending ?? 1) == 0, 60);
        await Frames(6);
        var before = TextsOf(_window).ToList();
        Check("надписи проходят через перевод (редактор и библиотека окон понимают друг друга)", Speaking.Works && before.Count(Tongue.HasRussian) > 40, $"надписей {before.Count}, русских {before.Count(Tongue.HasRussian)}");

        _window.SetLanguage(english: true);
        await Frames(6);
        int main = LeftIn("главное окно", _window), all = TextsOf(_window).Count();
        await WindowShot("english_main.png");
        Check("English: главное окно на английском сразу, без перезапуска", all > 40 && main <= all / 50 && _window.TopMenuHeaders.Count > 5, $"надписей {all}, осталось русских {main}");

        // the sections of the library, the properties of things and of a creature
        foreach (var tab in _window.Palette.Sections.Select(s => s.Title).ToList())
        {
            _window.ShowLibrary(tab);
            await Frames(4);
            LeftIn("библиотека: " + tab, _window);
        }
        await WindowShot("english_library.png");
        if (_window.OpenedLevel is { } level)
        {
            foreach (var m in level.Markers.Take(40).GroupBy(m => m.GetType()).Select(g => g.First()).Concat(level.Markers.Where(m => m.Record is Eck.Core.Levels.RfcCreature).Take(1)))
            {
                _window.SetSelection([m]);
                await Frames(5);
                LeftIn("свойства: " + m.Title, _window);
            }
        }
        await WindowShot("english_properties.png");

        // the windows
        var app = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
        async Task Look(string name, Func<object?> open)
        {
            var were = app.Windows.ToList();
            try
            {
                open();
            }
            catch (Exception ex)
            {
                _left["ОШИБКА: " + name] = new(StringComparer.Ordinal) { ex.Message };
                return;
            }
            await Frames(8);
            foreach (var w in app.Windows.Except(were).ToList())
            {
                LeftIn(name, w);
                PlainShot(w, "english_" + name + ".png");
                w.Close();
            }
            await Frames(2);
        }
        await Look("abilities", () => _window.ShowAbilities());
        await Look("ai", () => _window.ShowAi());
        await Look("body", () => _window.ShowBody());
        await Look("coop", () => _window.ShowCoop());
        await Look("together", () => _window.ShowTogether());
        await Look("folder", () => _window.ShowGameFolder());
        await Look("mod", () => _window.ShowBuildMod());
        await Look("build", () => _window.ShowGameBuild());
        await Look("motions", () =>
        {
            // with one of the kit's in it: the words of its settings, the ability that is made of it
            var w = _window.ShowMotions();
            w?.AddReady("kick");
            if (w?.Motion is { } l)
                _window.ShowAbilities()?.NewTechnique(l);
            return w;
        });
        await Look("net", () => _window.ShowNet());
        await Look("physics", () => _window.ShowPhysics());
        await Look("plugins", () => _window.ShowPluginsWindow());
        await Look("powers", () => _window.ShowPowers());
        await Look("races", () => _window.ShowRaces());
        await Look("rules", () => _window.ShowRules());
        await Look("snapshots", () => _window.ShowSnapshots());
        await Look("talks", () => _window.ShowTalks());
        await Look("events", () => _window.ShowEvents());
        await Look("hotkeys", () => _window.ShowHotkeys());
        await Look("launch", () => _window.RunTestCopy());

        // the menus: their words are made when they open
        foreach (var top in _window.TopMenus)
        {
            top.Open();
            await Frames(3);
            foreach (var popup in top.GetVisualDescendants().OfType<Popup>().Where(p => p.IsOpen && p.Child != null))
                LeftIn("меню " + top.Header, popup.Child!);
            top.Close();
            await Frames(1);
        }
        File.WriteAllLines(Path.Combine(_dir, "language_left.txt"), _left.SelectMany(l => l.Value.Select(t => l.Key + "\t" + t)));
        int left = _left.Values.SelectMany(v => v).Distinct().Count();
        Check("English: окна и меню редактора на английском", left <= 25, $"осталось русских надписей: {left} — {string.Join(" | ", _left.Values.SelectMany(v => v).Distinct().Take(6))}");

        _window.SetLanguage(english: false);
        await Frames(6);
        var after = TextsOf(_window).Count(Tongue.HasRussian);
        Check("Русский: всё вернулось", after > 40 && !Tongue.English, $"русских надписей {after}");
    }
}
