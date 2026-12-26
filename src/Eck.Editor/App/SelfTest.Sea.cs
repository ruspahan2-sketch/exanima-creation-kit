using System.Numerics;
using Eck.Core.Characters;
using Eck.Core.Levels;

namespace Eck.Editor.App;

/// <summary>
/// The sea from the inside (0.9.81), on the island: an eye that is in the water sees the water, its bottom and its surface from below, no dry desert under the sky; and the hair of whoever has his head under it does not lie on
/// top of the sea (0.9.80 in the game, the user: «Волосы под водой видны»). A part of <see cref="IslandChecks"/>.
/// </summary>
public sealed partial class SelfTest
{
    private async Task SeaChecks(Action<Vector3, Vector3, float> look, Func<Task> ready)
    {
        const string eye = "глаз под морем видит воду: дно в сине-зелёной мгле, поверхность снизу", hair = "волосы того, кто с головой под водой, не лежат поверх моря";
        var world = _window.World;
        var view = _window.View;
        // (a field of view chosen before moves a camera back or forth to keep what it looks at as large as it was: these stand where they are put)
        var chosen = view.FreeFov;
        view.SetFreeFov(null);
        // off the beach, where the sea is over a man's head
        Vector3? place = null;
        float sheet = 0;
        for (float z = 12_000; z < 19_000 && place == null; z += 50)
            if (world.Water?.SheetAt(-1260, z) is { Sea: true } here && here.Sheet - here.Bottom is > 270 and < 330 && world.Water.SheetAt(-1260, z + 500) is { } next && next.Sheet - next.Bottom > 270)
                (place, sheet) = (new Vector3(-1260, here.Bottom, z), here.Sheet);
        if (_window.Document is not { } doc || _window.Builder is not { } builder || place is not { } at)
        {
            Check(eye, false, "места с глубиной около трёх метров у берега нет");
            view.SetFreeFov(chosen);
            return;
        }

        var head = at + new Vector3(0, 150, 0);
        look(head, head + new Vector3(200, 60, 1000), 60);
        await ready();
        var inside = await Shot("sea_inside.png");
        double wet = Share(inside, 0, 0, 1, 1, (r, g, b) => g > r + 6 && b > r + 6);
        look(new Vector3(at.X, sheet + 120, at.Z), head + new Vector3(200, 200, 1000), 60);
        await ready();
        await Shot("sea_outside.png");
        Check(eye, wet > 0.9, FormattableString.Invariant($"глубина {sheet - at.Y:0} см, цвета воды {wet:P0} картинки"));

        // a man with fair hair and nothing on (so no hood) on the bottom, from above; then the same without the sheets: is he there at all
        bool OfHair(Render.RenderItem i) => i.Model.Path.Package.Equals(HairLook.Package, StringComparison.OrdinalIgnoreCase);
        var human = _window.OpenedLevel?.Markers.FirstOrDefault(m => m.Look?.RaceId == 1 && m.Record is { } r && doc.CharacterOf(r) is { } c && CharacterRecord.Type(c) == CharacterRecord.Version7)?.Record;
        var man = human == null ? null : _window.AddCreature(7, "opponent01", at);
        if (man != null)
            doc.SetCharacter(man, new HairLook(9, false, 60, 220, 0, 0).Write((BodyBuild.Plain with { Female = false }).Write(CharacterRecord.WithWorn(doc.CharacterOf(human!)!, []))), "причёска для проверки");
        bool IsHair(Render.RenderItem i) => OfHair(i) && Vector2.Distance(new Vector2(i.Ball.X, i.Ball.Z), new Vector2(at.X, at.Z)) < 80;
        await Until(() => builder.Pending == 0 && world.Items.Exists(IsHair), 60);
        _window.Select(null);
        look(new Vector3(at.X + 120, sheet + 380, at.Z + 160), head, 24);
        await ready();
        var under = await Shot("sea_hair.png");
        var sheets = world.Items.Where(i => i.Model.IsWater && i.Visible).ToList();
        sheets.ForEach(i => i.Visible = false);
        await Frames(4);
        var dry = await Shot("sea_hair_dry.png");
        sheets.ForEach(i => i.Visible = true);
        static bool Warm(int r, int g, int b) => r > b + 12;
        double shows = Share(under, 0.465, 0.42, 0.535, 0.54, Warm), had = Share(dry, 0.465, 0.42, 0.535, 0.54, Warm);
        Check(hair, world.Items.Exists(IsHair) && had > 0.2 && shows < 0.005, FormattableString.Invariant($"человек {human != null}, причёска {world.Items.Exists(IsHair)}; тёплого цвета на месте головы: без воды {had:P1}, под водой {shows:P1}"));
        _window.UndoEdit();
        _window.UndoEdit();
        view.SetFreeFov(chosen);
        await Frames(2);

        static double Share((int W, int H, byte[] Rgba)? shot, double x0, double y0, double x1, double y1, Func<int, int, int, bool> such)
        {
            if (shot is not var (w, h, rgba))
                return 0;
            int all = 0, are = 0;
            for (int y = (int)(h * y0); y < (int)(h * y1); y++)
                for (int x = (int)(w * x0); x < (int)(w * x1); x++, all++)
                    if (such(rgba[(y * w + x) * 4], rgba[(y * w + x) * 4 + 1], rgba[(y * w + x) * 4 + 2]))
                        are++;
            return all == 0 ? 0 : are / (double)all;
        }
    }
}
