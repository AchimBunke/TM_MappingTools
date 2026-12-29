using System.Runtime.CompilerServices;
using GBX.NET;
using GBX.NET.Engines.GameData;
using GBX.NET.Engines.Meta;
using GBX.NET.Engines.MwFoundations;
using GBX.NET.Engines.Plug;
using TM_MappingTools.Services;

namespace TM_MappingTools.Model;

/// <summary>Finds and replaces the materials and the collision physics of an item or block.</summary>
public static class ItemMaterialAccess
{
    /// <summary>
    /// A mesh with its separate collision shapes. Most items have no shapes, the mesh is the collision there and
    /// gets its physics from the materials.
    /// </summary>
    private sealed record Part(List<CPlugMaterialUserInst> Materials, List<CPlugSurface> Shapes, CPlugSolid2Model? Mesh);

    public static void Read(CGameItemModel item, string itemPath, GameMaterialCatalog catalog, ItemSetContent content)
    {
        var parts = GetParts(item);
        foreach (var group in parts.SelectMany(p => p.Materials).Where(HasLink).GroupBy(m => catalog.FullLink(m.Link!), StringComparer.OrdinalIgnoreCase))
        {
            if (!content.Materials.TryGetValue(group.Key, out var material))
                content.Materials[group.Key] = material = new ItemSetMaterial { Link = group.Key };
            material.ItemCount++;
            material.Physics.UnionWith(group.Select(m => m.SurfacePhysicId));
        }
        foreach (var surface in parts.SelectMany(p => p.Shapes).SelectMany(GetSurfaces).Distinct())
        {
            var key = surface.ToString();
            content.Surfaces[key] = (surface, content.Surfaces.GetValueOrDefault(key).ItemCount + 1);
        }
        if (!parts.Any(p => p.Materials.Any(HasLink)))
            content.WithoutMaterials.Add(itemPath);
    }

    /// <summary>Applies the mapping. Returns true if anything was changed. The item can only be saved afterwards, its meshes have no readable vertices anymore.</summary>
    /// <param name="warnings">Collision surfaces that could not be assigned to one material and meshes that don't fit the new material.</param>
    public static bool Replace(CGameItemModel item, ItemSetOutput mapping, GameMaterialCatalog catalog, List<string> warnings)
    {
        var changed = false;
        var parts = GetParts(item);
        var replacedLinks = new Dictionary<CPlugMaterialUserInst, string>(ReferenceEqualityComparer.Instance);
        foreach (var part in parts)
        {
            // old physics -> new physics of all materials that have it, collision shapes don't know their material
            var physicsChanges = new Dictionary<CPlugSurface.MaterialId, HashSet<CPlugSurface.MaterialId>>();
            foreach (var material in part.Materials)
            {
                var oldPhysics = material.SurfacePhysicId;
                if (HasLink(material) && mapping.Materials.TryGetValue(catalog.FullLink(material.Link!), out var replacement))
                {
                    var oldLink = material.Link!;
                    changed |= Replace(material, replacement, catalog, isCrystal: part.Mesh is null);
                    if (material.Link != oldLink)
                        replacedLinks[material] = oldLink;
                }
                if (!physicsChanges.TryGetValue(oldPhysics, out var targets))
                    physicsChanges[oldPhysics] = targets = [];
                targets.Add(material.SurfacePhysicId);
            }

            var surfaces = new Dictionary<CPlugSurface.MaterialId, CPlugSurface.MaterialId>();
            foreach (var surface in part.Shapes.SelectMany(GetSurfaces).Distinct())
            {
                if (mapping.Surfaces.TryGetValue(surface, out var target))
                    surfaces[surface] = target;
                else if (!physicsChanges.TryGetValue(surface, out var targets))
                    continue;
                else if (targets.Count == 1)
                    surfaces[surface] = targets.First();
                else
                    warnings.Add($"collision surface {surface} is used by materials that now have different physics ({string.Join(", ", targets)}), it was kept");
            }
            foreach (var shape in part.Shapes)
                changed |= ReplaceSurfaces(shape, surfaces);
        }
        var meshes = parts.Select(p => p.Mesh).OfType<CPlugSolid2Model>().Distinct().ToArray();
        ItemMeshUvs.Adapt(meshes, replacedLinks, catalog, warnings);
        ItemMeshUvs.KeepStoredVertices(meshes);
        return changed;
    }

    /// <summary>Physics of a material after the replacement.</summary>
    public static CPlugSurface.MaterialId GetPhysics(CPlugSurface.MaterialId current, MaterialReplacement replacement, GameMaterialCatalog catalog) => replacement.PhysicsMode switch
    {
        PhysicsMode.Custom => replacement.Physics,
        // decals, effects etc. must not become solid
        PhysicsMode.Auto when replacement.Link.Trim().Length > 0 && current != CPlugSurface.MaterialId.NotCollidable
            => catalog.Find(replacement.Link)?.Physics ?? current,
        _ => current,
    };

    private static bool Replace(CPlugMaterialUserInst material, MaterialReplacement replacement, GameMaterialCatalog catalog, bool isCrystal)
    {
        var physics = GetPhysics(material.SurfacePhysicId, replacement, catalog);
        var changed = physics != material.SurfacePhysicId;
        material.SurfacePhysicId = physics;

        if (replacement.Link.Trim().Length == 0)
            return changed;

        material.Link = catalog.FullLink(replacement.Link);
        // compiled meshes only use a full link with this flag, short names are stored without it
        if (!isCrystal)
            material.IsUsingGameMaterial = true;
        return true;
    }

    private static bool HasLink(CPlugMaterialUserInst material) => !string.IsNullOrEmpty(material.Link);

    private static List<Part> GetParts(CGameItemModel item)
    {
        var parts = new List<Part>();
        // variants can share nodes, each one must be replaced only once
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        Visit(item.EntityModel);
        Visit(item.EntityModelEdition);
        return parts;

        void Visit(CMwNod? node)
        {
            if (node is null || !visited.Add(node))
                return;
            switch (node)
            {
                case CGameCommonItemEntityModelEdition edition:
                    Visit(edition.MeshCrystal);
                    Visit(edition.CustomHitShapeCrystal);
                    Visit(edition.CustomMoveShapeCrystal);
                    break;
                case CGameBlockItem block:
                    foreach (var variant in block.CustomizedVariants)
                        Visit(variant.Crystal);
                    break;
                case CPlugCrystal crystal:
                    AddPart(crystal.Materials.Select(m => m.MaterialUserInst), [], null);
                    break;
                case CGameCommonItemEntityModel common:
                    Visit(common.StaticObject);
                    break;
                case CPlugPrefab prefab:
                    foreach (var entity in prefab.Ents)
                        Visit(entity.Model);
                    break;
                case NPlugItem_SVariantList variants:
                    foreach (var variant in variants.Variants ?? [])
                        Visit(variant.EntityModel);
                    break;
                case CPlugStaticObjectModel staticObject:
                    AddPart(GetMaterials(staticObject.Mesh), [staticObject.Shape], staticObject.Mesh);
                    break;
                case CPlugDynaObjectModel dynaObject:
                    AddPart(GetMaterials(dynaObject.Mesh), [dynaObject.StaticShape, dynaObject.DynaShape], dynaObject.Mesh);
                    break;
            }
        }

        void AddPart(IEnumerable<CPlugMaterialUserInst?> materials, CPlugSurface?[] shapes, CPlugSolid2Model? mesh) =>
            parts.Add(new Part(
                materials.OfType<CPlugMaterialUserInst>().Where(visited.Add).ToList(),
                shapes.OfType<CPlugSurface>().Where(visited.Add).ToList(),
                mesh));
    }

    private static IEnumerable<CPlugMaterialUserInst?> GetMaterials(CPlugSolid2Model? mesh) =>
        (mesh?.CustomMaterials?.Select(m => m.MaterialUserInst) ?? []).Concat(mesh?.MaterialInsts ?? []);

    // Physics is stored twice: static collision reads it from the triangles, moving parts from the list of surface ids.

    private static IEnumerable<CPlugSurface.MaterialId> GetSurfaces(CPlugSurface shape)
    {
        var chunk = shape.GetChunk<CPlugSurface.Chunk0900C003>();
        var ids = (chunk?.U04 ?? []).Concat(chunk?.U02 ?? []).Select(id => (CPlugSurface.MaterialId)(id & 0xFF));
        var materials = shape.Materials.Select(m => m.SurfaceId).OfType<CPlugSurface.MaterialId>();
        var triangles = shape.Surf is CPlugSurface.Mesh { Triangles: { } meshTriangles } ? meshTriangles.Select(t => (CPlugSurface.MaterialId)t.U02) : [];
        return ids.Concat(materials).Concat(triangles).Distinct();
    }

    private static bool ReplaceSurfaces(CPlugSurface shape, Dictionary<CPlugSurface.MaterialId, CPlugSurface.MaterialId> surfaces)
    {
        var changed = false;
        var chunk = shape.GetChunk<CPlugSurface.Chunk0900C003>();
        ReplaceIds(chunk?.U04);
        ReplaceIds(chunk?.U02);
        foreach (var material in shape.Materials)
            if (material.SurfaceId is { } id)
                material.SurfaceId = Map(id);
        if (shape.Surf is CPlugSurface.Mesh { Triangles: { } triangles })
            for (var i = 0; i < triangles.Length; i++)
                triangles[i] = triangles[i] with { U02 = (byte)Map((CPlugSurface.MaterialId)triangles[i].U02) };
        return changed;

        void ReplaceIds(ushort[]? ids)
        {
            for (var i = 0; i < ids?.Length; i++)
                ids[i] = (ushort)((ids[i] & 0xFF00) | (int)Map((CPlugSurface.MaterialId)(ids[i] & 0xFF)));
        }

        CPlugSurface.MaterialId Map(CPlugSurface.MaterialId id)
        {
            var target = surfaces.GetValueOrDefault(id, id);
            changed |= target != id;
            return target;
        }
    }
}
