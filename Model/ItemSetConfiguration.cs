using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using GBX.NET.Engines.Plug;
using TM_MappingTools.Services;

namespace TM_MappingTools.Model;

/// <summary>
/// The replacements of the Item Set Material Replacer as a JSON file. It does not depend on an item set:
/// materials a set doesn't have are kept and have no effect there.
/// </summary>
public static class ItemSetConfiguration
{
    private const string ToolId = "item-set-material-replacer";
    private const int CurrentVersion = 1;

    // readable instead of "\u002B", the file is never part of a web page
    private static readonly ItemSetConfigurationContext Context = new(new JsonSerializerOptions(ItemSetConfigurationContext.Default.Options)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });

    public static byte[] Save(IEnumerable<ItemSetVariantGroup> groups) => JsonSerializer.SerializeToUtf8Bytes(new ConfigurationJson
    {
        Tool = ToolId,
        Version = CurrentVersion,
        Groups = groups.Select(g => new GroupJson
        {
            IncludeOriginal = g.IncludeOriginal,
            Variants = g.Variants.Select(v => new VariantJson
            {
                Name = v.Name,
                Materials = v.Materials.Where(m => !m.Value.IsEmpty).OrderBy(m => m.Key, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(m => m.Key, MaterialJson? (m) => new() { ReplaceWith = m.Value.Link, Physics = m.Value.PhysicsValue }),
                CollisionShapes = v.Surfaces.OrderBy(s => s.Key.ToString()).ToDictionary(s => s.Key.ToString(), string? (s) => s.Value.ToString()),
                Names = v.Names.Where(n => n.From.Length > 0).Select(n => new NameJson { From = n.From, To = n.To }).ToList(),
            }).ToList(),
        }).ToList(),
    }, Context.ConfigurationJson);

    /// <exception cref="InvalidDataException">The file is no configuration of this tool or contains an unknown surface.</exception>
    public static List<ItemSetVariantGroup> Load(byte[] json, GameMaterialCatalog catalog)
    {
        ConfigurationJson? configuration;
        try
        {
            // some text editors add a byte order mark
            var text = json.AsSpan();
            configuration = JsonSerializer.Deserialize(text.StartsWith("\uFEFF"u8) ? text[3..] : text, Context.ConfigurationJson);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"The file is not valid: {ex.Message}", ex);
        }
        if (configuration?.Tool != ToolId || configuration.Groups is not { Count: > 0 } groups)
            throw new InvalidDataException("The file is not a configuration of the Item Set Material Replacer.");
        if (configuration.Version > CurrentVersion)
            throw new InvalidDataException("The configuration was saved with a newer version of this tool. Reload the page and try again.");

        return groups.Select(g => new ItemSetVariantGroup
        {
            IncludeOriginal = g.IncludeOriginal,
            Variants = (g.Variants ?? []).Select(v => ReadVariant(v, catalog)).ToList(),
        }).ToList();
    }

    private static ItemSetVariant ReadVariant(VariantJson json, GameMaterialCatalog catalog)
    {
        var variant = new ItemSetVariant { Name = json.Name ?? "" };
        foreach (var (link, material) in json.Materials ?? [])
        {
            var replacement = new MaterialReplacement { Link = material?.ReplaceWith?.Trim() ?? "" };
            if (!string.IsNullOrWhiteSpace(material?.Physics) && !replacement.TrySetPhysicsValue(material.Physics))
                throw UnknownSurface(material.Physics);
            if (!replacement.IsEmpty)
                variant.Materials[catalog.FullLink(link)] = replacement;
        }
        foreach (var (from, to) in json.CollisionShapes ?? [])
            variant.Surfaces[ReadSurface(from)] = ReadSurface(to);
        variant.Names.AddRange((json.Names ?? []).Select(n => new NameReplacement { From = n.From ?? "", To = n.To ?? "" }));
        return variant;
    }

    private static CPlugSurface.MaterialId ReadSurface(string? name) =>
        Enum.TryParse<CPlugSurface.MaterialId>(name, ignoreCase: true, out var surface) && Enum.IsDefined(surface) ? surface : throw UnknownSurface(name);

    private static InvalidDataException UnknownSurface(string? name) => new($"The configuration contains an unknown surface: \"{name}\".");
}

// Layout of the file. Everything can be missing or null because files can be edited by hand.

internal sealed class ConfigurationJson
{
    public string? Tool { get; set; }
    public int Version { get; set; }
    public List<GroupJson>? Groups { get; set; }
}

internal sealed class GroupJson
{
    public bool IncludeOriginal { get; set; }
    public List<VariantJson>? Variants { get; set; }
}

internal sealed class VariantJson
{
    public string? Name { get; set; }

    /// <summary>Key: material link.</summary>
    public Dictionary<string, MaterialJson?>? Materials { get; set; }

    /// <summary>Surface to surface.</summary>
    public Dictionary<string, string?>? CollisionShapes { get; set; }

    public List<NameJson>? Names { get; set; }
}

internal sealed class MaterialJson
{
    public string? ReplaceWith { get; set; }

    /// <summary>"Auto", "Keep" or a surface.</summary>
    public string? Physics { get; set; }
}

internal sealed class NameJson
{
    public string? From { get; set; }
    public string? To { get; set; }
}

// generated code instead of reflection, the published app is trimmed
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true,
    ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true)]
[JsonSerializable(typeof(ConfigurationJson))]
internal sealed partial class ItemSetConfigurationContext : JsonSerializerContext;
