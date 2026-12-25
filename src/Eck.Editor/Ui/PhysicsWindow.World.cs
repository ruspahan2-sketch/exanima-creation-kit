using Avalonia;
using Avalonia.Controls;
using Eck.Core.Diagnostics;
using Eck.Core.Physics;

namespace Eck.Editor.Ui;

/// <summary>«Физика мира» (spec §10.1, 0.9.49): gravity, air resistance and friction of the whole game, for the test copy.</summary>
public sealed partial class PhysicsWindow
{
    /// <summary>The project's numbers of the world's physics as they are now (the self-test reads them).</summary>
    public WorldPhysics World => ReadWorld();

    private WorldPhysics ReadWorld()
    {
        if (_project() is not { } project)
            return new WorldPhysics();
        try
        {
            return WorldPhysics.Load(project);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            _state.Text = $"{WorldPhysics.File} не читается: {ex.Message}";
            _state.Foreground = Ui.Bad;
            return new WorldPhysics();
        }
    }

    /// <summary>The world's numbers in the right panel instead of the model's.</summary>
    public void ShowWorld()
    {
        _props.Children.Clear();
        var world = ReadWorld();
        var game = WorldPhysics.Game;
        bool edit = _project() != null;
        _props.Children.Add(Ui.Title("Физика мира"));
        _props.Children.Add(Wrap("Числа самого движка — для всего сразу: вещей, обстановки, людей. Действуют в тестовой копии (F5) и в моде для игроков, только для " +
                                 "сборки игры V 0.9.5.2g. Сама игра не меняется.", Ui.Dim));
        if (!edit)
            _props.Children.Add(Wrap("Для правок откройте или создайте проект (меню «Файл»).", Ui.Bad));
        void Row(string label, string tag, float now, float usual, float min, float max, decimal step, string help, Action<WorldPhysics, float> set)
        {
            _props.Children.Add(Label(label));
            var box = new NumericUpDown
            {
                Minimum = (decimal)min, Maximum = (decimal)max, Increment = step, Value = Math.Round((decimal)now, 3), FormatString = "0.###", Width = 160, IsEnabled = edit, Tag = tag,
            };
            box.ValueChanged += (_, _) =>
            {
                if (box.Value is { } v)
                    Later(() => ChangeWorld(w => set(w, (float)v)));
            };
            var back = Ui.Button($"Как в игре ({usual:0.###})", () => ChangeWorld(w => set(w, usual)));
            back.IsEnabled = edit && MathF.Abs(now - usual) > 0.005f;
            _props.Children.Add(Ui.Row(box, back));
            _props.Children.Add(Wrap(help, Ui.Dim));
        }
        Row("Тяжесть, м/с²", "world-gravity", world.Gravity ?? game.Gravity, MathF.Round(game.Gravity, 2), WorldPhysics.MinGravity, WorldPhysics.MaxGravity, 0.5m,
            "Как быстро всё падает: Земля 9,81, Луна 1,62.", (w, v) => w.Gravity = v);
        Row("Сопротивление, % скорости за секунду", "world-resistance", world.Resistance ?? game.Resistance, game.Resistance, WorldPhysics.MinResistance, WorldPhysics.MaxResistance, 5m,
            "Сколько скорости гаснет за секунду само, без касаний. На малой скорости (меньше 40 и 20 см/с) игра гасит сильнее — комплект меняет и это, чтобы вещи успокаивались.",
            (w, v) => w.Resistance = v);
        Row("Трение", "world-friction", world.Friction ?? game.Friction, game.Friction, WorldPhysics.MinFriction, WorldPhysics.MaxFriction, 0.05m,
            "Как цепко вещи держатся за пол и друг за друга. " +
            (WorldPhysics.SlidesOver(world.Friction ?? game.Friction) is var over and > 0
                ? $"Сейчас: на ровном полу вещь скользит, пока движется быстрее {over:0.##} м/с, медленнее — встаёт. 0 — скользит всегда, как по льду."
                : "Сейчас вещи скользят всегда, как по льду.") +
            " У ступней людей и у вещей в руках своё число — оно не меняется.", (w, v) => w.Friction = v);
        _props.Children.Add(Wrap("Отскока в движке нет: столкнувшееся тело только выталкивается наружу (код игры). Поэтому упругости здесь нет.", Ui.Dim));
        if (_model == null)
            return;
        var model = Ui.Button("К модели", ShowProperties);
        model.Margin = new Thickness(0, 10, 0, 0);
        _props.Children.Add(model);
    }

    private void ChangeWorld(Action<WorldPhysics> change)
    {
        if (_project() is not { } project)
            return;
        var world = ReadWorld();
        change(world);
        try
        {
            WorldPhysics.Save(project, world);
            _state.Text = $"Физика мира: {WorldPhysics.Describe(world)} — в проекте, в игру по F5 (тестовая копия).";
            _state.Foreground = Ui.Dim;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _state.Text = "Физика мира не сохранена: " + ex.Message;
            _state.Foreground = Ui.Bad;
            Log.Error("physics", "Физика мира не сохранена", ex);
        }
        ShowWorld();
    }
}
