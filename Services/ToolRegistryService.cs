using TM_MappingTools.Model;

namespace TM_MappingTools.Services;

public class ToolRegistryService
{
    public IReadOnlyList<ToolRegistryEntry> ToolEntries { get; } = new List<ToolRegistryEntry>
    {
        new(
            Category: "Clip",
            Href: "player-attached-triangles",
            IconClass: "bi-paperclip",
            Title: "Player-Attached 3D Triangles",
            Description: "Attach 3D triangles to the player.",
            SourceAliases: new[] { "player-attached", "triangles", "player triangles" }),

        new(
            Category: "Clip",
            Href: "optimize-keyframe-animations",
            IconClass: "bi-bezier",
            Title: "Optimize Keyframe Animations",
            Description: "Reduce redundant animation keyframes to shrink filesize.",
            SourceAliases: new[] { "keyframe", "optimize keyframe" }),

        new(
            Category: "Clip",
            Href: "optimize-triangle-compression",
            IconClass: "bi-grid-3x3",
            Title: "Optimize Triangle Compression",
            Description: "Improve MediaTracker triangle compression.",
            SourceAliases: new[] { "triangle compression", "optimize triangle" }),

        new(
            Category: "Clip",
            Href: "import-triangle-animation",
            IconClass: "bi-collection-play",
            Title: "Import Triangle Animation",
            Description: "Import .obj animation from Blender and create triangle animations.",
            SourceAliases: new[] { "import triangle", "triangle animation import" }),

        new(
            Category: "Map",
            Href: "map-item-replacer",
            IconClass: "bi-shuffle",
            Title: "Map Item Replacer",
            Description: "Coming Soon...",
            SourceAliases: new[] { "map replacer", "item replacer" }),

        new(
            Category: "Item",
            Href: "moving-item-creator",
            IconClass: "bi-box-arrow-in-right",
            Title: "Moving Item Creator",
            Description: "Create moving items from source items.",
            SourceAliases: new[] { "moving item", "item creator" }),

        new(
            Category: "Map",
            Href: "embedded-item-extractor",
            IconClass: "bi-box-arrow-up",
            Title: "Embedded Item Extractor",
            Description: "Extract embedded items and blocks from a map.",
            SourceAliases: new[] { "embedded item", "item extractor" }),

        new(
            Category: "Item",
            Href: "gate-variant-creator",
            IconClass: "bi-lightning-charge-fill",
            Title: "Gate Variant Creator",
            Description: "Create variants of gate items for every effect.",
            SourceAliases: new[] { "gate variant", "variant creator" }),
        new(
            Category: "Item",
            Href: "gate-variant-creator-standalone",
            IconClass: "bi-lightning-charge-fill",
            Title: "Gate Variant Creator (Standalone)",
            Description: "Create variants of gate items for every effect.",
            SourceAliases: new[] { "gate variant standalone", "variant creator standalone" }),
        new(
            Category: "Item",
            Href: "variant-item-creator",
            IconClass: "bi-layers",
            Title: "Variant Item Creator",
            Description: "Combine multiple items into one item with variants.",
            SourceAliases: new[] { "variant item", "item variants", "variant item creator" }),
        new(
            Category: "Clip",
            Href: "project-3D-triangles",
            IconClass: "bi-back",
            Title: "Project 3D Triangles",
            Description: "Project 3D triangles to 2D triangles.",
            SourceAliases: new[] { "project 3D triangles", "3D triangles" }),
        new(
            Category: "Map",
            Href: "mediatracker-deduplication",
            IconClass: "bi-intersect",
            Title: "MediaTracker Deduplicator",
            Description: "Deduplicate MediaTracker tracks and blocks in a map.",
            SourceAliases: new[] { "mediatracker deduplicator", "deduplicate mediatracker" }),
        new(
            Category: "Item",
            Href: "item-model-converter",
            IconClass: "bi-arrow-left-right",
            Title: "Item Model Converter",
            Description: "Convert item models between different types.",
            SourceAliases: new[] { "item model converter", "convert item model" }),
        new(
            Category: "Item",
            Href: "item-placement-editor",
            IconClass: "bi-arrows-move",
            Title: "Item Placement Editor",
            Description: "Edit placement parameters for items.",
            SourceAliases: new[] { "item placement editor", "edit placement parameter" }),
        new(
            Category: "Item",
            Href: "item-light-editor",
            IconClass: "bi-lightbulb",
            Title: "Item Light Editor",
            Description: "Edit all light properties of the lights inside an item.",
            SourceAliases: new[] { "item light editor", "edit item lights" }),
        new(
            Category: "Item",
            Href: "item-podium-creator",
            IconClass: "bi-trophy",
            Title: "Item Podium Creator",
            Description: "Read and write the podium slots of an item.",
            SourceAliases: new[] { "item podium creator", "item podium", "podium" }),
        new(
            Category: "Item",
            Href: "item-attachment-editor",
            IconClass: "bi-link-45deg",
            Title: "Item Attachment Editor",
            Description: "Edit the attachment locations and definitions of an item.",
            SourceAliases: new[] { "item attachment editor", "attachment editor", "attachments" }),
        new(
            Category: "Item",
            Href: "item-archetype-editor",
            IconClass: "bi-boxes",
            Title: "Item Archetype Editor",
            Description: "Turn an item into a vanilla item while keeping its own name, icon and placement.",
            SourceAliases: new[] { "item archetype editor", "vanilla archetype", "archetype" }),
        new(
            Category: "Item",
            Href: "item-set-material-replacer",
            IconClass: "bi-palette2",
            Title: "Item Set Material Replacer",
            Description: "Replace materials, collision physics and names in a whole folder of items, for several sets at once.",
            SourceAliases: new[] { "item set material replacer", "item set", "material replacer" }),
    };

    public string GetIconForSource(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
            return "bi-tools";

        var s = source.Trim();

        var exact = ToolEntries.FirstOrDefault(t =>
            string.Equals(t.Title, s, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(t.Href, s, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
            return exact.IconClass;

        var partial = ToolEntries.FirstOrDefault(t =>
            s.Contains(t.Title, StringComparison.OrdinalIgnoreCase) ||
            s.Contains(t.Href, StringComparison.OrdinalIgnoreCase) ||
            t.SourceAliases.Any(a => s.Contains(a, StringComparison.OrdinalIgnoreCase)));
        if (partial is not null)
            return partial.IconClass;

        return "bi-tools";
    }
}
