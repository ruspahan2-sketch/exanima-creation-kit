using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Formats.Rdb;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Core.Models;
using Eck.Editor.Render;

namespace Eck.Editor.Scene;

/// <summary>
/// One thing by itself (0.9.50): what the pictures of the library, the stage of the right panel and the ghost under the pointer
/// show — a model of the game, a weapon of its pieces, a garment in its dyes, a whole body dressed and armed. It stands as its
/// file has it (a body — with its feet at the origin).
/// </summary>
public sealed record StageScene(IReadOnlyList<RenderItem> Items, Vector3 Min, Vector3 Max)
{
    public Vector3 Centre => (Min + Max) / 2;
    public Vector3 Size => Max - Min;

    /// <summary>The same things as items of another world, turned and moved by <paramref name="at"/>.</summary>
    public List<RenderItem> Copy(Matrix4x4 at, string layer, bool castShadows = false) =>
        Items.Select(i => new RenderItem(i.Model, i.World * at, i.Part) { Layer = layer, CastShadows = castShadows, MaterialOverride = i.MaterialOverride, Tint = i.Tint }).ToList();

    public static StageScene Of(CpuModel model, CpuMaterial? cloth = null) =>
        new([new RenderItem(model, Matrix4x4.Identity) { MaterialOverride = cloth }], model.BoundsMin, model.BoundsMax);

    private static Task<CpuModel?> Model(ModelLibrary library, AssetPath path)
    {
        var read = new TaskCompletionSource<CpuModel?>();
        library.Request(path, (m, _) => read.TrySetResult(m));
        return read.Task;
    }

    private static Task<T?> Work<T>(ModelLibrary library, Func<T?> work) where T : class
    {
        var done = new TaskCompletionSource<T?>();
        library.RunAsync(work, (r, _) => done.TrySetResult(r));
        return done.Task;
    }

    /// <summary>
    /// An item of objdb.rdb as the game shows it lying in a level: a file of Objects.rpk, a garment in its own cloth and dyes
    /// (without them its file is a grey shade map), a weapon the game puts together of pieces. Null — there is nothing to show.
    /// </summary>
    public static async Task<StageScene?> Item(ModelLibrary library, GameData game, RdbDatabase db, uint id)
    {
        if (db.Model(id) is not { Length: > 0 } model)
            return null;
        if (model.StartsWith('@'))
        {
            var part = db.Part(id, RdbPart.Weapon);
            return await Work(library, () => library.Weapon(game, model, part, WorldBuilder.ExampleSeed(id))) is { } weapon ? Of(weapon) : null;
        }
        if (await Model(library, new AssetPath(LevelObjects.Library, model)) is not { } cpu)
            return null;
        return Of(cpu, await Cloth(library, game, cpu, id));
    }

    private static async Task<CpuMaterial?> Cloth(ModelLibrary library, GameData game, CpuModel cpu, uint id)
    {
        var surface = cpu.Materials.FirstOrDefault(m => m.Name.StartsWith('&'));
        return surface == null ? null
            : await Work(library, () => Outfit.Of(game, [id], null).FirstOrDefault() is { } garment ? library.Garment(game, garment, surface.Name) : null);
    }

    /// <summary>
    /// A model file by itself. A garment's file has no colours of its own: it gets those of the first item of the game made of
    /// it (<paramref name="itemOf"/>).
    /// </summary>
    public static async Task<StageScene?> File(ModelLibrary library, GameData game, AssetPath path, Func<string, uint?>? itemOf)
    {
        if (await Model(library, path) is not { } cpu)
            return null;
        return Of(cpu, itemOf?.Invoke(path.Entry) is { } id ? await Cloth(library, game, cpu, id) : null);
    }

    /// <summary>A garment as it is worn, for one the game has no model of on the floor (the ogre's armour), in the cloth and dyes of the item.</summary>
    public static async Task<StageScene?> Worn(ModelLibrary library, GameData game, uint id, AssetPath path) =>
        await Model(library, path) is { } cpu ? Of(cpu, await Cloth(library, game, cpu, id)) : null;

    /// <summary>A body in the game's stance, in what it wears and holds (<see cref="WorldBuilder.AddCharacter"/>).</summary>
    public static async Task<StageScene?> Body(ModelLibrary library, Func<GameData, CharacterLook?>? look,
        Func<GameData, IReadOnlyList<Apparel>>? worn = null, Func<GameData, IReadOnlyList<HeldItem>>? held = null)
    {
        var world = new RenderWorld();
        var builder = new WorldBuilder(world, library);
        builder.AddCharacter(Vector3.Zero, 0, null, worn, look: look, held: held);
        // the parts come one by one: the body, its clothes, its hair, what is in its hands
        for (int i = 0; i < 1500 && builder.Pending > 0; i++)
            await Task.Delay(10);
        if (world.Items.Count == 0)
            return null;
        var min = world.Items.Select(i => i.WorldBounds.Min).Aggregate(Vector3.Min);
        var max = world.Items.Select(i => i.WorldBounds.Max).Aggregate(Vector3.Max);
        return new StageScene(world.Items.ToList(), min, max);
    }

    /// <summary>A simple shape of the kit in one of the game's materials, as it will stand in the level.</summary>
    public static async Task<StageScene?> Shape(ModelLibrary library, GameData game, string kind, string material)
    {
        var sizes = ShapeSizes.Default(kind);
        return await Work(library, () =>
        {
            var file = OwnModels.ShapeFile(game, sizes, material);
            var path = new AssetPath(GameData.OwnModels, "eckshape_" + kind);
            var data = ModelBuilder.Build(file, true);
            var materials = data.MaterialNames.ToDictionary(n => n, n => library.MaterialOf(game, n, file, path), StringComparer.OrdinalIgnoreCase);
            return ModelLibrary.FromData(path + "|" + material, path, data, materials);
        }) is { } cpu ? Of(cpu) : null;
    }
}
