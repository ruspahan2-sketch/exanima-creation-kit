using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;

namespace Eck.Core.Projects;

/// <summary>
/// An editor scene: objects from the game libraries with transforms; optionally based on a game level
/// (<see cref="Level"/>), then it is exported as that level with its placements replaced.
/// Space = game space: right-handed, Y up, game units (≈ centimetres: the human model is 179 units tall).
/// Format 2 (stage 2) uses the game's placement rule: the model is shown in its object space (the root node's own
/// matrix, an authoring offset, is replaced by the object's transform), position = that origin, rotation = Euler
/// degrees in the order YXZ, scale per axis — see <see cref="SceneTransform"/>.
/// Format 1 (stage 1) stood the bottom centre of the file-space bounds at the position; <see cref="SceneUpgrade"/>
/// converts it.
/// </summary>
public sealed class SceneDocument
{
    public const int CurrentFormat = 2;
    public const string SpaceText = "game axes: right-handed, Y up, units ≈ cm; position = object origin as in a level placement; rotation degrees YXZ";

    public int Format { get; set; } = CurrentFormat;
    public string Name { get; set; } = "";
    public string Space { get; set; } = SpaceText;
    /// <summary>Set when the scene is a game level (null for a free scene).</summary>
    public SceneLevel? Level { get; set; }
    public List<SceneObject> Objects { get; set; } = new();

    public static SceneDocument Load(string path)
    {
        SceneDocument s;
        try
        {
            s = EckJson.Load<SceneDocument>(path);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Файл сцены повреждён ({ex.Message}). Предыдущие версии лежат в папке backups.", ex);
        }
        if (s.Format > CurrentFormat)
            throw new InvalidDataException($"Сцена сохранена более новой версией комплекта (формат {s.Format}).");
        var ids = new HashSet<string>();
        foreach (var o in s.Objects)
        {
            var problems = o.Repair();
            if (!ids.Add(o.Id))
            {
                o.Id = SceneObject.NewId();
                problems.Add("повторяющийся id заменён");
            }
            foreach (var p in problems)
                Log.Warn("scene", $"{Path.GetFileName(path)}: объект «{o.Name}»: {p}");
        }
        Log.Info("scene", $"Загружена сцена «{s.Name}»: {s.Objects.Count} объектов");
        return s;
    }

    public void Save(string path, string? backupDir)
    {
        EckJson.Save(path, this, backupDir);
        Log.Info("scene", $"Сцена «{Name}» сохранена: {Objects.Count} объектов → {path}");
    }
}

public sealed class SceneObject
{
    public string Id { get; set; } = NewId();
    public string Name { get; set; } = "";
    /// <summary>Game resource, e.g. "Objlib.rpk/apothshelf01".</summary>
    public string Asset { get; set; } = "";
    [JsonConverter(typeof(CompactFloatsConverter))]
    public float[] Position { get; set; } = [0, 0, 0];
    [JsonConverter(typeof(CompactFloatsConverter))]
    public float[] Rotation { get; set; } = [0, 0, 0];
    [JsonConverter(typeof(CompactFloatsConverter))]
    public float[] Scale { get; set; } = [1, 1, 1];
    /// <summary>Placement fields of an object imported from a game level (null for objects added in the editor).</summary>
    public ScenePlacement? Game { get; set; }

    public static string NewId() => Guid.NewGuid().ToString("N")[..12];

    public SceneObject Clone() => new()
    {
        Id = NewId(),
        Name = Name,
        Asset = Asset,
        Position = (float[])Position.Clone(),
        Rotation = (float[])Rotation.Clone(),
        Scale = (float[])Scale.Clone(),
        Game = Game?.Clone(),
    };

    [JsonIgnore]
    public AssetPath? AssetRef => Assets.AssetPath.TryParse(Asset, out var p) ? p : null;

    [JsonIgnore]
    public Vector3 PositionV
    {
        get => new(Position[0], Position[1], Position[2]);
        set => Position = [value.X, value.Y, value.Z];
    }

    [JsonIgnore]
    public Vector3 RotationV
    {
        get => new(Rotation[0], Rotation[1], Rotation[2]);
        set => Rotation = [value.X, value.Y, value.Z];
    }

    [JsonIgnore]
    public Vector3 ScaleV
    {
        get => new(Scale[0], Scale[1], Scale[2]);
        set => Scale = [value.X, value.Y, value.Z];
    }

    /// <summary>Fixes values a hand-edited file may break; returns what was fixed.</summary>
    public List<string> Repair()
    {
        var fixes = new List<string>();
        if (string.IsNullOrWhiteSpace(Id))
        {
            Id = NewId();
            fixes.Add("пустой id");
        }
        Position = Fix(Position, 0, "позиция");
        Rotation = Fix(Rotation, 0, "поворот");
        Scale = Fix(Scale, 1, "масштаб");
        for (int i = 0; i < 3; i++)
        {
            if (Math.Abs(Scale[i]) < 1e-4f)
            {
                Scale[i] = 1;
                fixes.Add("нулевой масштаб заменён на 1");
            }
        }
        if (!Assets.AssetPath.TryParse(Asset, out _))
            fixes.Add($"неверная ссылка на ресурс «{Asset}»");
        return fixes;

        float[] Fix(float[]? v, float def, string what)
        {
            if (v is { Length: 3 } && v.All(float.IsFinite))
                return v;
            fixes.Add($"неверное поле «{what}» заменено");
            var r = new float[] { def, def, def };
            if (v != null)
            {
                for (int i = 0; i < Math.Min(3, v.Length); i++)
                {
                    if (float.IsFinite(v[i]))
                        r[i] = v[i];
                }
            }
            return r;
        }
    }
}

/// <summary>The game level a scene is based on.</summary>
public sealed class SceneLevel
{
    /// <summary>
    /// Level file the scene was made from, e.g. "Resource.rpk/menuscene.rfc". The export takes everything except the
    /// placements from this file (walls and floors, level meshes, lights, object base, environment) and writes the
    /// scene's objects as its placements; the playtest copy gets the result under the same name.
    /// </summary>
    public string Source { get; set; } = "";

    [JsonIgnore]
    public AssetPath? SourceRef => AssetPath.TryParse(Source, out var p) ? p : null;
}

/// <summary>
/// Fields of a level placement kept for the export (their meaning is not decoded, see docs/RESEARCH.md §4.7):
/// flags, two numbers and sub-chunks (rope / cloth state of hanging objects and banners), plus the stored matrix so an
/// untouched object is written back bit for bit.
/// </summary>
public sealed class ScenePlacement
{
    public uint Flags { get; set; }
    public uint Unknown68 { get; set; }
    public uint Unknown72 { get; set; }
    /// <summary>The 16 stored name bytes (hex) when they differ from the plain name of the asset.</summary>
    public string? NameRaw { get; set; }
    /// <summary>
    /// The stored matrix (9 rotation numbers + position). The export reuses its rotation part while the object's
    /// rotation and scale still equal their values at import, and the whole matrix while the position does too.
    /// </summary>
    [JsonConverter(typeof(CompactFloatsConverter))]
    public float[]? Matrix { get; set; }
    public List<SceneRawChunk>? SubChunks { get; set; }

    public ScenePlacement Clone() => new()
    {
        Flags = Flags,
        Unknown68 = Unknown68,
        Unknown72 = Unknown72,
        NameRaw = NameRaw,
        Matrix = (float[]?)Matrix?.Clone(),
        SubChunks = SubChunks?.Select(c => new SceneRawChunk { Type = c.Type, Data = c.Data }).ToList(),
    };
}

/// <summary>A chunk kept as is: type and base64 data.</summary>
public sealed class SceneRawChunk
{
    public uint Type { get; set; }
    public string Data { get; set; } = "";
}

/// <summary>
/// Writes a float array on one line ("[1, 0, 0]") so scene files stay readable; reads any JSON number array. A number
/// that is not finite (the game's files have a few NaN) is written as its bit pattern, e.g. "0x7FC00000", and read
/// back exactly, so a stored matrix survives saving bit for bit.
/// </summary>
public sealed class CompactFloatsConverter : JsonConverter<float[]>
{
    public override float[]? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
            return null;
        if (reader.TokenType != JsonTokenType.StartArray)
            throw new JsonException("ожидался массив чисел");
        var values = new List<float>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            values.Add(reader.TokenType switch
            {
                JsonTokenType.Number => reader.GetSingle(),
                JsonTokenType.String => Special(reader.GetString()),
                _ => throw new JsonException("ожидалось число"),
            });
        }
        return values.ToArray();
    }

    public override void Write(Utf8JsonWriter writer, float[] value, JsonSerializerOptions options)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        writer.WriteRawValue("[" + string.Join(", ", value.Select(v => float.IsFinite(v)
            ? v.ToString("R", inv)
            : $"\"0x{BitConverter.SingleToUInt32Bits(v):X8}\"")) + "]");
    }

    private static float Special(string? s)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (s != null && s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && uint.TryParse(s.AsSpan(2), System.Globalization.NumberStyles.HexNumber, inv, out var bits))
            return BitConverter.UInt32BitsToSingle(bits);
        if (float.TryParse(s, System.Globalization.NumberStyles.Float, inv, out var v))
            return v;
        throw new JsonException($"не число: «{s}»");
    }
}
