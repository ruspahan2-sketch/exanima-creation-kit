using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.CompilerServices;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;
using Eck.Core.Physics;

namespace Eck.Core.Models;

/// <summary>A material of the game offered for own models: its name, what it looks like, how wide its picture lies and how it sounds.</summary>
/// <param name="Name">The name in the game's materials.</param>
/// <param name="Title">What it is, for the user.</param>
/// <param name="Group">«Камень», «Дерево», «Металл», «Прочее».</param>
/// <param name="Size">Centimetres one repeat of the picture takes: the median over the game's own models with it.</param>
/// <param name="Home">A model of Objlib.rpk (or a level of Resource.rpk) that carries the record; null — a library has it.</param>
/// <param name="Physics">Physical material (<see cref="PhysicsMaterials"/>): the sound of a blow.</param>
public sealed record GameMaterialInfo(string Name, string Title, string Group, float Size, string? Home, string Physics);

/// <summary>
/// Materials for own models (0.9.48): a selection of the game's own (tiling pictures only), and records written by the
/// kit for own pictures. A record has the 184-byte header the game's loader reads (FUN_10006cc60) and a 56-byte layer
/// for each picture; the constants are those of the game's own materials (879 of Objlib.rpk compared).
/// </summary>
public static class GameMaterials
{
    public static readonly IReadOnlyList<GameMaterialInfo> All =
    [
        new("ub6wl01", "кладка", "Камень", 455, "arch ubb02 a01", "stn"),
        new("ubbpwl01", "кладка старая", "Камень", 480, "exanima08.rfc", "stn"),
        new("uw01wall00", "кладка светлая", "Камень", 425, "uw01_wallbrk14", "stn"),
        new("ubmawl00", "тёсаные блоки", "Камень", 450, "wallex_ubm f1", "stn"),
        new("ub6ci01", "кирпич", "Камень", 250, "slumwl ub07 a06", "stn"),
        new("walllmsg01", "плиты со мхом", "Камень", 440, "brick gotha a01", "stn"),
        new("sandstonewall a1", "песчаник", "Камень", 450, "arenao1.rfc", "stn"),
        new("gothastonesmtha", "камень гладкий", "Камень", 310, "column gotha a01", "stn"),
        new("stone_sm t05", "камень светлый", "Камень", 615, "amphb ub06 a01", "stn"),
        new("marblegreen01", "мрамор", "Камень", 420, null, "stn"),
        new("trn_rocka01", "скала", "Камень", 700, "boulder tnk2 a01", "stn"),
        new("apoawl01", "штукатурка", "Камень", 450, "divide plsb a01", "stn"),
        new("uw01_fl00", "мостовая", "Камень", 675, null, "stn"),
        new("floorstn b01", "плиты пола", "Камень", 500, "fireplace a", "stn"),
        new("floort5drt 01", "мраморный пол", "Камень", 600, "ub6_aphth_floor", "stn"),
        new("floor tc tr a01", "терракотовый пол", "Камень", 675, "flrtrn tca1 a01", "cer"),
        new("certerracotta02", "терракота", "Камень", 160, "amph trcb a01", "cer"),
        new("ub6wlint01", "земля с камнями", "Камень", 360, "bridge ub07 a01a", "stn"),
        new("roofsltb01", "сланец", "Камень", 425, "roofslt a01br1", "stn"),
        new("wodpl02", "доски", "Дерево", 270, null, "wod"),
        new("wodpl10", "доски с гвоздями", "Дерево", 90, null, "wod"),
        new("woddrkam01", "доски тёмные", "Дерево", 350, "bench wdodm b01", "wod"),
        new("wodol01", "дерево старое", "Дерево", 225, null, "wod"),
        new("wododlmossa01", "дерево со мхом", "Дерево", 375, "bandstand a01", "wod"),
        new("wodod02", "дерево гладкое", "Дерево", 195, null, "wod"),
        new("wod dark a01", "дерево тёмное", "Дерево", 180, null, "wod"),
        new("wodlacquered01", "дерево лакированное", "Дерево", 240, null, "wod"),
        new("wodbr13", "кора", "Дерево", 185, "barricade g", "wod"),
        new("barkmoss01", "кора со мхом", "Дерево", 190, "bridge wrgam a1", "wod"),
        new("mtliron03", "железо ржавое", "Металл", 125, null, "mtl"),
        new("mtliron04", "железо", "Металл", 155, null, "mtl"),
        new("metal old b01", "железо старое", "Металл", 190, null, "mth"),
        new("mtlbrassuw01", "латунь", "Металл", 215, null, "mtlm"),
        new("thatchroofa", "солома", "Прочее", 580, "building ubb c1", "wkr"),
        new("wickertile02", "плетёнка", "Прочее", 60, null, "wkr"),
        new("cltsk01d", "мешковина", "Прочее", 180, null, "clt"),
        new("hrtasnw02", "живая плоть", "Прочее", 620, "hrta grwth 01 b", "fls"),
        new("jpnrwalla01", "листва стеной", "Прочее", 375, "jpra_arch l a01", "wkr"),
    ];

    public const string Default = "ub6wl01";
    /// <summary>One repeat of a picture the kit knows nothing about.</summary>
    public const float DefaultSize = 300f;

    public static GameMaterialInfo? Of(string name) => All.FirstOrDefault(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>«кладка (камень)» — or the game's name when it is none of the selection.</summary>
    public static string Title(string name) => Of(name) is { } m ? $"{m.Title} ({m.Group.ToLowerInvariant()})" : name;

    private static readonly ConditionalWeakTable<GameData, ConcurrentDictionary<string, RfcMaterial?>> Found = new();

    /// <summary>
    /// The record of a material of the game: from the libraries of materials, else from the model the selection names.
    /// Null — the game has no such material (another version of it).
    /// </summary>
    public static RfcMaterial? Find(GameData game, string name) =>
        Found.GetOrCreateValue(game).GetOrAdd(name.ToLowerInvariant(), n =>
        {
            if (game.LibraryMaterials.TryGetValue(n, out var library))
                return library.Material;
            if (Of(n)?.Home is not { } home)
                return null;
            var path = home.EndsWith(".rfc", StringComparison.OrdinalIgnoreCase) ? new AssetPath("Resource.rpk", home) : new AssetPath("Objlib.rpk", home);
            try
            {
                return game.FindEntry(path) == null ? null : game.ReadModel(path).FindMaterial(n);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or EckFormatException)
            {
                Log.Warn("models", $"Материал {n} из {path}: {ex.Message}");
                return null;
            }
        });

    // ---------------------------------------------------------------- own records

    /// <summary>Pictures of an own material by their names in the packages (null — none).</summary>
    public sealed record Pictures(string? Colour, string? Normal = null, string? Specular = null, string? Gloss = null);

    /// <summary>
    /// A material for an own picture: the game's standard shading (type 1), F0 of a dull surface (0.2353 as on most of the
    /// game's stone and wood), <paramref name="gloss"/> 0…1 (roughness = 1 − gloss × the picture's green), the physical
    /// material <paramref name="physics"/>.
    /// </summary>
    public static RfcMaterial Make(string name, Vector3 colour, Pictures pictures, float gloss, string physics, bool cutout = false, bool twoSided = false)
    {
        int layers = new[] { pictures.Colour, pictures.Normal, pictures.Specular, pictures.Gloss }.Count(p => p != null);
        var r = new byte[RfcMaterial.HeaderSize + layers * RfcMaterial.LayerSize];
        void F(int at, float v) => BinaryPrimitives.WriteSingleLittleEndian(r.AsSpan(at), v);
        void U(int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(at), v);
        F(0x0C, 1);
        (float x, float y, float z) = (Math.Clamp(colour.X, 0, 1), Math.Clamp(colour.Y, 0, 1), Math.Clamp(colour.Z, 0, 1));
        F(0x10, x);
        F(0x14, y);
        F(0x18, z);
        F(0x1C, 1);
        // what it mirrors: with a picture of the surface the game takes metal's own colour × linear(this) × 3 — a third gives it as it is
        float mirror = pictures.Specular != null ? 0.6125f : 0.23529412f;
        foreach (int at in new[] { 0x20, 0x24, 0x28 })
            F(at, mirror);
        F(0x2C, 1);
        F(0x34, 0.5f);
        F(0x38, 1);
        F(0x3C, Math.Clamp(gloss, 0.02f, 1f));
        F(0x40, 1);
        U(0x44, cutout ? 0x4100u : 0x100u);
        uint uses = (pictures.Colour != null ? RfcMaterialLayer.KindDiffuse : 0) | (pictures.Normal != null ? RfcMaterialLayer.KindNormal : 0) |
                    (pictures.Specular != null ? RfcMaterialLayer.KindSpecular : 0) | (pictures.Gloss != null ? RfcMaterialLayer.KindGloss : 0);
        U(0x48, uses | 7 | (twoSided ? 0x10u : 0));
        U(0x4C, 0x100);
        U(0x50, 1);
        U(0x54, 0x70000);
        F(0x5C, 2);
        F(0x68, 2);
        F(0x84, 1);
        F(0x88, 1);
        U(0x90, pictures.Normal != null ? 0x17u : 0x13u);
        U(0x94, 1);
        PhysicsMaterials.Bytes(physics).CopyTo(r.AsSpan(PhysicsMaterials.CodeOffset));
        int p = RfcMaterial.HeaderSize;
        foreach (var (kind, picture) in new[] { (RfcMaterialLayer.KindDiffuse, pictures.Colour), (RfcMaterialLayer.KindNormal, pictures.Normal), (RfcMaterialLayer.KindSpecular, pictures.Specular), (RfcMaterialLayer.KindGloss, pictures.Gloss) })
        {
            if (picture == null)
                continue;
            U(p, kind);
            U(p + 4, RfcMaterial.LayerSize);
            F(p + 12, 1);
            float amount = kind == RfcMaterialLayer.KindDiffuse ? 0.75f : 0.5f;
            F(p + 16, amount);
            F(p + 20, amount);
            F(p + 24, amount);
            F(p + 28, 1);
            // the picture is named and lies in a package of textures (FUN_100071b80: 0x10 a name, 0x20 look in the packages)
            U(p + 32, 0x30);
            Name16.From(picture).Raw.CopyTo(r.AsSpan(p + 40));
            p += RfcMaterial.LayerSize;
        }
        return new RfcMaterial(Name16.From(name), r);
    }
}
