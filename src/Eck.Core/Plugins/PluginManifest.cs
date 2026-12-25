using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Eck.Core.Plugins;

/// <summary>A plugin another plugin needs: its id and the oldest version that will do (null — any).</summary>
public sealed record PluginRequirement(string Id, string? Version = null);

/// <summary>
/// <c>plugin.json</c> of a plugin folder:
/// <code>
/// { "id": "hello", "name": "Пример", "version": "1.0.0", "author": "…", "description": "…",
///   "api": 1, "kit": "0.9.13", "kitMax": null, "assembly": "HelloPlugin.dll",
///   "requires": [ { "id": "other", "version": "1.2" } ] }
/// </code>
/// <c>api</c> — the plugin API version it was written for (<see cref="PluginApi.Version"/>); <c>kit</c> — the oldest kit
/// version it works with, <c>kitMax</c> — the newest (optional).
/// </summary>
public sealed partial record PluginManifest
{
    public const string FileName = "plugin.json";

    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Version { get; init; } = "";
    public string? Author { get; init; }
    public string? Description { get; init; }
    public int Api { get; init; }
    public string? Kit { get; init; }
    public string? KitMax { get; init; }
    public string Assembly { get; init; } = "";
    public List<PluginRequirement> Requires { get; init; } = new();

    [JsonIgnore]
    public string Title => (Name.Length > 0 ? Name : Id) + (Version.Length > 0 ? " " + Version : "");

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static PluginManifest Parse(string json) =>
        JsonSerializer.Deserialize<PluginManifest>(json, Json) ?? throw new JsonException("пустой plugin.json");

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    [GeneratedRegex("^[a-z0-9][a-z0-9._-]{0,63}$")]
    private static partial Regex IdPattern();

    /// <summary>What is wrong with the manifest by itself (empty — nothing); the kit's version is checked here too.</summary>
    public List<string> Problems(string kitVersion)
    {
        var list = new List<string>();
        if (!IdPattern().IsMatch(Id))
            list.Add($"id «{Id}» — нужны строчные латинские буквы, цифры, «.», «-», «_» (до 64 знаков)");
        if (Version.Length == 0)
            list.Add("нет версии (version)");
        if (Api < PluginApi.MinVersion || Api > PluginApi.Version)
            list.Add(Api < PluginApi.MinVersion
                ? $"написан для API плагинов {Api}, комплект даёт API {PluginApi.MinVersion}–{PluginApi.Version} — нужна новая версия плагина"
                : $"написан для API плагинов {Api}, а этот комплект знает только API до {PluginApi.Version} — обновите комплект");
        if (!string.IsNullOrWhiteSpace(Kit) && Mods.ModOrder.CompareVersions(kitVersion, Kit) < 0)
            list.Add($"нужен комплект {Kit} или новее (этот — {kitVersion})");
        if (!string.IsNullOrWhiteSpace(KitMax) && Mods.ModOrder.CompareVersions(kitVersion, KitMax) > 0)
            list.Add($"проверен с комплектом до {KitMax} (этот — {kitVersion}) — нужна новая версия плагина");
        if (Assembly.Length == 0 || Assembly != Path.GetFileName(Assembly) || !Assembly.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            list.Add($"сборка «{Assembly}» — нужно имя файла .dll в папке плагина");
        foreach (var r in Requires)
        {
            if (string.IsNullOrWhiteSpace(r.Id))
                list.Add("в requires — плагин без id");
            else if (r.Id == Id)
                list.Add("плагин требует сам себя");
        }
        return list;
    }
}
