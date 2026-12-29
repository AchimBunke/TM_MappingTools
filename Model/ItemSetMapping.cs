using System.Text.RegularExpressions;
using GBX.NET.Engines.Plug;

namespace TM_MappingTools.Model;

public enum PhysicsMode { Auto, Keep, Custom }

/// <summary>What happens to one material of the item set. Without a link only the physics can change.</summary>
public sealed class MaterialReplacement
{
    public string Link { get; set; } = "";
    public PhysicsMode PhysicsMode { get; set; }
    public CPlugSurface.MaterialId Physics { get; set; }

    public bool IsEmpty => Link.Trim().Length == 0 && PhysicsMode != PhysicsMode.Custom;

    /// <summary>"Auto", "Keep" or the surface.</summary>
    public string PhysicsValue => PhysicsMode == PhysicsMode.Custom ? Physics.ToString() : PhysicsMode.ToString();

    /// <summary>Returns false and changes nothing if the value is no <see cref="PhysicsValue"/>.</summary>
    public bool TrySetPhysicsValue(string? value)
    {
        if (string.Equals(value, nameof(PhysicsMode.Auto), StringComparison.OrdinalIgnoreCase))
            PhysicsMode = PhysicsMode.Auto;
        else if (string.Equals(value, nameof(PhysicsMode.Keep), StringComparison.OrdinalIgnoreCase))
            PhysicsMode = PhysicsMode.Keep;
        else if (Enum.TryParse<CPlugSurface.MaterialId>(value, ignoreCase: true, out var surface) && Enum.IsDefined(surface))
            (PhysicsMode, Physics) = (PhysicsMode.Custom, surface);
        else
            return false;
        return true;
    }
}

public sealed class NameReplacement
{
    public string From { get; set; } = "";
    public string To { get; set; } = "";
}

/// <summary>One version of the item set, e.g. "Grass".</summary>
public sealed class ItemSetVariant
{
    public string Name { get; set; } = "";

    /// <summary>Key: full material link.</summary>
    public Dictionary<string, MaterialReplacement> Materials { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Surfaces of separate collision shapes. Surfaces that are not in here follow the materials.</summary>
    public Dictionary<CPlugSurface.MaterialId, CPlugSurface.MaterialId> Surfaces { get; init; } = [];

    public List<NameReplacement> Names { get; init; } = [];

    public ItemSetVariant Copy(string name) => new()
    {
        Name = name,
        Materials = Materials.ToDictionary(
            m => m.Key,
            m => new MaterialReplacement { Link = m.Value.Link, PhysicsMode = m.Value.PhysicsMode, Physics = m.Value.Physics },
            StringComparer.OrdinalIgnoreCase),
        Surfaces = new(Surfaces),
        Names = Names.Select(n => new NameReplacement { From = n.From, To = n.To }).ToList(),
    };
}

/// <summary>Variants that exclude each other. Several groups are combined with each other.</summary>
public sealed class ItemSetVariantGroup
{
    public bool IncludeOriginal { get; set; }
    public List<ItemSetVariant> Variants { get; init; } = [];
}

/// <summary>One output set: the picked variant of every group merged into one mapping.</summary>
public sealed class ItemSetOutput
{
    public required string Label { get; init; }
    public Dictionary<string, MaterialReplacement> Materials { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<CPlugSurface.MaterialId, CPlugSurface.MaterialId> Surfaces { get; } = [];
    public Dictionary<string, string> Names { get; } = [];

    /// <summary>Extra root folder, only set if this output would overwrite the files of another one.</summary>
    public string Folder { get; private set; } = "";

    private Regex? _nameRegex;

    /// <summary>Replaces all name parts at once, so swapping two names works. The longest match wins.</summary>
    public string MapName(string name)
    {
        if (Names.Count == 0)
            return name;
        _nameRegex ??= new Regex(string.Join('|', Names.Keys.OrderByDescending(k => k.Length).Select(Regex.Escape)));
        return _nameRegex.Replace(name, m => Names[m.Value]);
    }

    public string MapPath(ItemSetFile file)
    {
        var segments = file.Path.Split('/');
        for (var i = 0; i < segments.Length - 1; i++)
            segments[i] = MapName(segments[i]);
        // other files keep their name, items can refer to them (textures, sounds, ...)
        if (file.IsItem)
            segments[^1] = MapName(segments[^1][..^file.ExtensionLength]) + segments[^1][^file.ExtensionLength..];
        var path = string.Join('/', segments);
        return Folder.Length == 0 ? path : $"{Folder}/{path}";
    }

    /// <summary>All combinations of the groups. Problems that have to be fixed by the user are added to <paramref name="issues"/>.</summary>
    public static IReadOnlyList<ItemSetOutput> CreateAll(IReadOnlyList<ItemSetVariantGroup> groups, IReadOnlyList<ItemSetFile> files, List<ValidationIssue> issues)
    {
        var errors = new HashSet<string>();
        IEnumerable<ItemSetVariant?[]> combinations = [[]];
        foreach (var group in groups)
        {
            ItemSetVariant?[] options = group.IncludeOriginal || group.Variants.Count == 0 ? [null, .. group.Variants] : [.. group.Variants];
            combinations = combinations.SelectMany(c => options.Select(o => (ItemSetVariant?[])[.. c, o]));
        }
        var outputs = combinations.Select(c => Merge(c.OfType<ItemSetVariant>().ToArray(), errors)).ToArray();

        var pathsByOutput = outputs.Select(o => files.Where(f => f.IsItem).Select(o.MapPath).ToArray()).ToArray();
        for (var i = 0; i < outputs.Length; i++)
        {
            var paths = pathsByOutput[i];
            if (paths.FirstOrDefault(p => p.Split('/').Any(s => !IsValidFileName(s))) is { } invalid)
                errors.Add($"{outputs[i].Label}: the name mappings create an invalid name: {invalid}");
            else if (paths.GroupBy(p => p, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } duplicate)
                errors.Add($"{outputs[i].Label}: the name mappings give {duplicate.Count()} items the same name: {duplicate.Key}");
        }

        // outputs that share a file name would overwrite each other, so all of them get an own folder
        var shared = pathsByOutput.SelectMany(p => p.Distinct(StringComparer.OrdinalIgnoreCase))
            .GroupBy(p => p, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var usedFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < outputs.Length; i++)
        {
            if (!pathsByOutput[i].Any(shared.Contains))
                continue;
            var name = string.Concat(outputs[i].Label.Select(c => InvalidNameChars.Contains(c) || c < ' ' ? '_' : c)).Trim(' ', '.');
            var folder = name.Length == 0 ? "Set" : name;
            for (var n = 2; !usedFolders.Add(folder); n++)
                folder = $"{name} {n}";
            outputs[i].Folder = folder;
        }
        if (usedFolders.Count > 0 && errors.Count == 0)
            issues.Add(new(ValidationSeverity.Warning,
                $"{usedFolders.Count} sets would get the same file names, so each one is put into its own folder. Add name mappings to avoid that."));

        issues.AddRange(errors.Select(e => new ValidationIssue(ValidationSeverity.Error, e)));
        return outputs;
    }

    private static ItemSetOutput Merge(ItemSetVariant[] variants, HashSet<string> errors)
    {
        var output = new ItemSetOutput { Label = variants.Length == 0 ? "Original" : string.Join(" + ", variants.Select(v => v.Name.Trim())) };
        foreach (var variant in variants)
        {
            foreach (var (link, replacement) in variant.Materials.Where(m => !m.Value.IsEmpty))
                if (!output.Materials.TryAdd(link, replacement))
                    errors.Add($"{output.Label}: {link} is replaced more than once. Replace it in one group only.");
            foreach (var (from, to) in variant.Surfaces)
                if (!output.Surfaces.TryAdd(from, to) && output.Surfaces[from] != to)
                    errors.Add($"{output.Label}: the collision surface {from} is replaced more than once. Replace it in one group only.");
            foreach (var name in variant.Names.Where(n => n.From.Length > 0))
                if (!output.Names.TryAdd(name.From, name.To) && output.Names[name.From] != name.To)
                    errors.Add($"{output.Label}: the name \"{name.From}\" is replaced by both \"{output.Names[name.From]}\" and \"{name.To}\".");
        }
        return output;
    }

    private const string InvalidNameChars = "<>:\"/\\|?*";

    private static bool IsValidFileName(string name) =>
        name.Trim().Length > 0 && !name.StartsWith('.') && !name.EndsWith(' ') && !name.EndsWith('.') && !name.Any(c => InvalidNameChars.Contains(c) || c < ' ');
}
