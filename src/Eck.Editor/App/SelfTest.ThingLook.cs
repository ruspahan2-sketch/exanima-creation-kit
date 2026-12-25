using System.Numerics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Eck.Core.Characters;
using Eck.Core.Formats.Rfc;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Editor.Render;
using Eck.Editor.Ui;

namespace Eck.Editor.App;

/// <summary>
/// «Вид» of things (spec §7.3, §7.4; 0.9.47): a falchion put into the level gets another blade, brass on its guard, another
/// dye, wear — each an edit seen at once; a creature's garment is dyed and only that creature's; Ctrl+Z takes it all back.
/// </summary>
public sealed partial class SelfTest
{
    private async Task ThingLookChecks()
    {
        if (_window.Document is not { } doc || _window.Builder is not { } builder || _window.Game is not { } game || _window.Globals is not { } globals)
        {
            Check("«Вид» вещи", false, "нет уровня");
            return;
        }
        T? Field<T>(string tag) where T : Control => _window.PropertyLines.SelectMany(c => c.GetLogicalDescendants().OfType<T>().Prepend(c as T)).FirstOrDefault(c => c != null && Equals(c.Tag, tag));
        bool Dye(string tag, int number)
        {
            if ((Field<Button>(tag)?.Flyout as Flyout)?.Content is not DyePalette palette)
                return false;
            palette.Pick(number);
            return true;
        }
        async Task<bool> Edited(int edits)
        {
            await Until(() => doc.Edits == edits, 5);
            await Until(() => builder.Pending == 0, 20);
            await Frames(3);
            return doc.Edits == edits;
        }
        var before = doc.Write();
        int start = doc.Edits;

        // a weapon the game assembles, put on the floor
        const uint falchion = 12;
        _window.AddItemToLevel(falchion);
        await Until(() => _window.SelectedEntry is LevelObject { BuiltFromParts: true }, 20);
        if (_window.SelectedEntry is not LevelObject thing || thing.Instance.Ref != falchion)
        {
            Check("«Вид» оружия: фальшион положен", false, _window.StatusText);
            return;
        }
        var recipe = FactoryRecipe.Load(game, thing.Model)!;
        RenderItem? Shown() => _window.World.Items.FirstOrDefault(i => ReferenceEquals(i.Tag, thing));
        ForgedWeapon Look() => Forge.Look(recipe, Scene.Outfit.Weapon(game, thing.Instance.Ref, doc.File.ObjectDb?.Templates), Scene.WorldBuilder.ExampleSeed(thing.Instance.Ref));
        var first = Look();
        int blade = recipe.Parts.ToList().FindIndex(p => p.Name == "Blade"), guard = recipe.Parts.ToList().FindIndex(p => p.Name == "Guard");
        var modelBefore = Shown()?.Model;
        bool listed = Field<ComboBox>($"look-piece:{blade}")?.ItemCount == recipe.Parts[blade].Variants.Count + 1 && Field<TextBlock>("look-numbers")?.Text?.StartsWith("В игре с этими деталями") == true;
        await Close("thing_before.png");

        int other = first.Choices[blade] == 1 ? 2 : 1;
        if (Field<ComboBox>($"look-piece:{blade}") is { } blades)
            blades.SelectedIndex = other;
        bool ok = await Edited(start + 2);
        var second = Look();
        Check("«Вид» фальшиона: другой клинок из списка — свой шаблон с записанным набором, остальное как было, в виде сразу новый",
            listed && ok && (thing.Instance.Ref & RfcObjectInstance.LevelTemplateBit) != 0 && !second.Example && second.Choices[blade] == other &&
            second.Choices.Where((_, i) => i != blade).SequenceEqual(first.Choices.Where((_, i) => i != blade)) && Shown() is { } now && !ReferenceEquals(now.Model, modelBefore),
            $"список клинков {Field<ComboBox>($"look-piece:{blade}")?.ItemCount - 1}; детали {string.Join(",", first.Choices)} → {string.Join(",", second.Choices)}; шаблон {CharacterRecord.Code(thing.Instance.Ref)}; правок {doc.Edits - start}");

        // brass on the fittings, a dye, wear
        var brass = FactoryNames.Materials(0).FindIndex(m => m.Id == 21);
        if (Field<ComboBox>("look-material:0") is { } metals)
            metals.SelectedIndex = brass;
        ok = await Edited(start + 3);
        bool dyed = Dye("look-dye:1", 0xE4);
        ok &= dyed && await Edited(start + 4);
        if (Field<NumericUpDown>("look-wear") is { } wear)
            wear.Value = 90;
        ok &= await Edited(start + 5);
        var third = Look();
        await Close("thing_after.png");
        _window.ScrollPropertiesToEnd();
        await Frames(2);
        await WindowShot("window_thing.png");
        Check("«Вид»: латунь на оправе, краска рукояти 228, износ 90 % — в записи и в красках вида",
            ok && third.Materials[0].Material == 21 && third.Materials[1].Colour == 0xE4 && MathF.Abs(third.Wear - 0.9f) < 0.01f && third.Choices.SequenceEqual(second.Choices) &&
            Shown()?.Model.Materials[0].Source.Contains("медь матовая") == true && _window.View.Renderer?.ClothErrors.Count == 0,
            $"материалы {string.Join(" ", third.Materials.Select(m => $"{m.Material}:{m.Colour}"))}; износ {third.Wear:P0}; {Shown()?.Model.Materials[0].Source}");

        // «Другой набор»: as the game would draw one
        Field<Button>("look-random")?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ok = await Edited(start + 6);
        var fourth = Look();
        Check("«Другой набор» — другое оружие того же рецепта, записанное", ok && !fourth.Example && fourth.Key != third.Key && MathF.Abs(fourth.Wear - third.Wear) < 0.01f,
            $"детали {string.Join(",", third.Choices)} → {string.Join(",", fourth.Choices)}; материалы {string.Join(" ", fourth.Materials.Select(m => $"{m.Material}:{m.Colour}"))}");

        // a creature's garment: opened by its «Вид», the cloth dyed — only on this one
        var marker = _window.OpenedLevel!.Markers.FirstOrDefault(m => m.Record is { HasPose: false } r && m.Worn.Count > 0 && doc.CharacterOf(r) != null &&
                                                                      Scene.Outfit.Of(game, [m.Worn[0]], doc.File.ObjectDb?.Templates).Count == 1);
        if (marker?.Record is { } creature)
        {
            _window.Select(_window.World.Items.FirstOrDefault(i => ReferenceEquals(i.Tag, marker)));
            await Frames(2);
            Field<Button>("look-open:2")?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => Field<Button>("look-dye:0") != null, 5);
            var worn0 = Scene.Outfit.Of(game, [marker.Worn[0]], doc.File.ObjectDb?.Templates)[0];
            await CloseTo(creature.Position + new Vector3(0, 100, 0), 190, "worn_before.png", marker.Yaw + 0.3f);
            dyed = Dye("look-dye:0", 0xE3);
            ok = await Edited(start + 7);
            // the body is built anew
            await Until(() => _window.World.Items.Any(i => ReferenceEquals(i.Tag, marker) && IsClothes(i)) && builder.Pending == 0, 20);
            await Frames(3);
            var worn1 = Scene.Outfit.Of(game, [marker.Worn[0]], doc.File.ObjectDb?.Templates)[0];
            await CloseTo(creature.Position + new Vector3(0, 100, 0), 190, "worn_after.png", marker.Yaw + 0.3f);
            Field<Button>("look-dye:0")?.BringIntoView();
            await Frames(2);
            await WindowShot("window_worn.png");
            Check("«Вид» одежды существа: другая краска основы (227) — только на нём, на теле сразу",
                dyed && ok && worn0.Layers[0].Colour != 0xE3 && worn1.Layers[0].Colour == 0xE3 && worn1.Layers.Skip(1).SequenceEqual(worn0.Layers.Skip(1)) && worn1.Model == worn0.Model &&
                _window.World.Items.Where(i => ReferenceEquals(i.Tag, marker) && IsClothes(i)).SelectMany(i => i.Model.Materials).Any(m => m.Source.Contains("(краска 227)")),
                $"«{marker.Title}»: {worn0.Model}, краски {string.Join(" ", worn0.Layers.Select(l => l.Colour))} → {string.Join(" ", worn1.Layers.Select(l => l.Colour))}; вещь {CharacterRecord.Code(marker.Worn[0])}");
        }
        else
        {
            Check("«Вид» одежды существа: другая краска основы (227) — только на нём, на теле сразу", false, "одетого существа нет");
        }

        while (doc.Edits > start && doc.CanUndo)
            _window.UndoEdit();
        await Until(() => builder.Pending == 0, 20);
        await Frames(2);
        Check("Ctrl+Z подряд: уровень как был, байт в байт; вещи нет, краски прежние",
            doc.Write().AsSpan().SequenceEqual(before) && Shown() == null,
            $"правок {doc.Edits - start}; файл {(doc.Write().AsSpan().SequenceEqual(before) ? "совпадает" : "отличается")}");
        _window.Select(null);

        async Task Close(string name)
        {
            if (Shown() is { } item)
                await CloseTo((item.WorldBounds.Min + item.WorldBounds.Max) / 2, 75, name);
        }

        // the free camera above a point, a picture, the camera back
        async Task CloseTo(Vector3 point, float distance, string name, float yaw0 = 0)
        {
            var view = _window.View;
            var c = view.Camera;
            var (position, yaw, pitch, back, free) = (c.Position, c.Yaw, c.Pitch, c.Distance, view.FreeCamera);
            _window.SetWorkLight(true);
            _window.FreeCameraHere();
            view.Camera.Position = point + Vector3.Normalize(distance < 100 ? new Vector3(0.05f, 1, 0.05f) : new Vector3(MathF.Sin(yaw0), 0.15f, MathF.Cos(yaw0))) * distance;
            view.Camera.LookAt(point);
            await Frames(4);
            await Shot(name);
            _window.SetWorkLight(false);
            (view.Camera.Position, view.Camera.Yaw, view.Camera.Pitch, view.Camera.Distance) = (position, yaw, pitch, back);
            if (!free)
                view.ToCharacterCamera(false);
            await Frames(1);
        }
    }
}
