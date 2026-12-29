using System.Numerics;
using GBX.NET;
using GBX.NET.Engines.Plug;
using TM_MappingTools.Services;
using static GBX.NET.Engines.Plug.CPlugVertexStream;

namespace TM_MappingTools.Model;

/// <summary>
/// Adapts the vertices of compiled meshes to a new material. The game reads the lightmap from the second UV set if the
/// material has texture UVs and from the first one if it takes its texture from the world position.
/// Crystals (Mesh Modeler) store both by name, the game picks the right ones there.
/// </summary>
public static class ItemMeshUvs
{
    /// <summary>Texture size in meters for materials without a measured one.</summary>
    private const float DefaultTextureSize = 16;

    private const int MaxVertices = ushort.MaxValue + 1;
    private const int White = -1;

    private enum UvChange { None, RemoveTexture, AddTexture }

    private readonly record struct Conversion(UvChange Uvs, float TextureSize, bool AddColors);

    /// <param name="replaced">The replaced materials with their old link.</param>
    public static void Adapt(IEnumerable<CPlugSolid2Model> meshes, IReadOnlyDictionary<CPlugMaterialUserInst, string> replaced, GameMaterialCatalog catalog, List<string> warnings)
    {
        var uses = meshes.SelectMany(GetUses).ToArray();
        // meshes can share their geometry, but not necessarily the materials. Copying is slow, so it is only done if needed.
        var shared = uses.GroupBy(u => u.Visual).Where(g => g.Select(u => u.Conversion).Distinct().Count() > 1).Select(g => g.Key).ToHashSet();
        var converted = new Dictionary<(CPlugVisual, Conversion), CPlugVisualIndexedTriangles>();
        foreach (var place in uses.GroupBy(u => (u.Mesh, u.Geom.VisualIndex)).ToArray())
        {
            var visuals = place.Key.Mesh.Visuals!;
            var index = place.Key.VisualIndex;
            foreach (var group in place.GroupBy(u => u.Conversion))
            {
                var visual = group.First().Visual;
                if (group.Key != default)
                {
                    if (!converted.TryGetValue((visual, group.Key), out var result))
                        converted[(visual, group.Key)] = result = Convert(visual, group.Key, copy: shared.Contains(visual));
                    visual = result;
                }
                // the first group keeps the place, others need their own one
                if (index < 0)
                {
                    index = visuals.Count;
                    visuals.Add(visual);
                }
                else
                {
                    visuals[index] = visual;
                }
                foreach (var use in group)
                    use.Geom.VisualIndex = index;
                index = -1;
            }
        }

        IEnumerable<(CPlugSolid2Model Mesh, CPlugSolid2Model.ShadedGeom Geom, CPlugVisualIndexedTriangles Visual, Conversion Conversion)> GetUses(CPlugSolid2Model mesh)
        {
            var materials = mesh.CustomMaterials is { Length: > 0 } custom ? custom.Select(m => m.MaterialUserInst).ToArray() : [.. mesh.MaterialInsts ?? []];
            foreach (var geom in mesh.ShadedGeoms ?? [])
                if (geom.VisualIndex >= 0 && geom.VisualIndex < mesh.Visuals?.Count && mesh.Visuals[geom.VisualIndex] is CPlugVisualIndexedTriangles visual)
                    yield return (mesh, geom, visual, GetConversion(materials.ElementAtOrDefault(geom.MaterialIndex), visual));
        }

        Conversion GetConversion(CPlugMaterialUserInst? material, CPlugVisualIndexedTriangles visual)
        {
            if (material is null || !replaced.TryGetValue(material, out var oldLink) || catalog.Find(material.Link!) is not { } target
                || visual.VertexStreams.FirstOrDefault() is not { VertexCount: > 0 } stream)
                return default;

            var change = GetUvChange(catalog.Find(oldLink)?.Uvs, target, stream.UVs.Count);
            return new Conversion(change, change == UvChange.AddTexture ? target.TextureSize ?? DefaultTextureSize : 0, target.UsesVertexColors && stream.Colors.Count == 0);
        }

        UvChange GetUvChange(UvLayout? current, GameMaterial target, int uvSets)
        {
            // with two sets the first one is always the texture and the second one the lightmap
            if (uvSets >= 2)
                return target.Uvs == UvLayout.Lightmap ? UvChange.RemoveTexture : UvChange.None;
            if (target.Uvs is null || uvSets == 0 || current == target.Uvs)
                return UvChange.None;
            if (current == UvLayout.Lightmap)
                return UvChange.AddTexture;
            if (target.Uvs != UvLayout.Texture)
                warnings.Add($"{target.Link} needs a lightmap, but the mesh has none for this material. Its shadows can look wrong");
            return UvChange.None;
        }

        CPlugVisualIndexedTriangles Convert(CPlugVisualIndexedTriangles visual, Conversion conversion, bool copy)
        {
            var result = copy ? (CPlugVisualIndexedTriangles)visual.DeepClone() : visual;
            var stream = result.VertexStreams.First();
            var channels = ReadChannels(stream);
            switch (conversion.Uvs)
            {
                case UvChange.RemoveTexture:
                    var lightmap = channels[EPlugVDcl.TexCoord1];
                    RemoveUvs(channels);
                    channels[EPlugVDcl.TexCoord0] = lightmap;
                    break;
                case UvChange.AddTexture when !AddTexture(result, stream, channels, conversion.TextureSize):
                    warnings.Add("a mesh has too many vertices to create texture UVs for it, its texture and shadows can look wrong");
                    return visual;
            }
            if (conversion.AddColors)
                channels[EPlugVDcl.Color0] = Channel.Create(EPlugVDclType.ColorD3D, EPlugVDclSpace.Global2D, Enumerable.Repeat(White, stream.VertexCount).ToArray());
            WriteChannels(stream, channels);
            return result;
        }
    }

    private static void RemoveUvs(SortedDictionary<EPlugVDcl, Channel> channels)
    {
        for (var semantic = EPlugVDcl.TexCoord0; semantic <= EPlugVDcl.TexCoord7; semantic++)
            channels.Remove(semantic);
        // tangents follow the texture UVs
        channels.Remove(EPlugVDcl.TangentU);
        channels.Remove(EPlugVDcl.TangentV);
    }

    /// <summary>
    /// Projects the texture onto the mesh from the six sides of a box. Vertices between two sides are split.
    /// Returns false if the mesh gets too large for the 16 bit indices.
    /// </summary>
    private static bool AddTexture(CPlugVisualIndexedTriangles visual, CPlugVertexStream stream, SortedDictionary<EPlugVDcl, Channel> channels, float textureSize)
    {
        var positions = stream.Positions!;
        var normals = stream.Normals;
        var indices = visual.IndexBuffer!.Indices.ToArray();
        var vertices = new Dictionary<(int Vertex, int Side), int>();
        var sources = new List<(int Vertex, int Side)>();
        for (var i = 0; i + 2 < indices.Length; i += 3)
        {
            Vector3 a = positions[indices[i]], b = positions[indices[i + 1]], c = positions[indices[i + 2]];
            var side = GetSide(Vector3.Cross(b - a, c - a));
            for (var corner = i; corner < i + 3; corner++)
            {
                var key = (indices[corner], side);
                if (!vertices.TryGetValue(key, out var index))
                {
                    vertices[key] = index = sources.Count;
                    sources.Add(key);
                }
                indices[corner] = index;
            }
        }
        if (sources.Count > MaxVertices)
            return false;

        var uvs = new Vec2[sources.Count];
        var tangentUs = new int[sources.Count];
        var tangentVs = new int[sources.Count];
        for (var i = 0; i < sources.Count; i++)
        {
            var (vertex, side) = sources[i];
            var (u, v) = Sides[side];
            Vector3 position = positions[vertex];
            uvs[i] = new Vec2(Vector3.Dot(position, u) / textureSize, Vector3.Dot(position, v) / textureSize);
            Vector3 normal = normals is null ? Vector3.Cross(u, v) : normals[vertex];
            var tangent = u - normal * Vector3.Dot(normal, u);
            tangent = tangent.LengthSquared() > 1e-6f ? Vector3.Normalize(tangent) : u;
            tangentUs[i] = Pack(tangent);
            tangentVs[i] = Pack(Vector3.Cross(normal, tangent));
        }

        foreach (var (semantic, channel) in channels.ToArray())
            channels[semantic] = channel.Select(sources.Select(s => s.Vertex).ToArray());
        var lightmap = channels[EPlugVDcl.TexCoord0];
        RemoveUvs(channels);
        channels[EPlugVDcl.TexCoord0] = Channel.Create(EPlugVDclType.Float2, EPlugVDclSpace.Global2D, uvs);
        channels[EPlugVDcl.TexCoord1] = lightmap;
        channels[EPlugVDcl.TangentU] = Channel.Create(EPlugVDclType.Dec3N, EPlugVDclSpace.Local3D, tangentUs);
        channels[EPlugVDcl.TangentV] = Channel.Create(EPlugVDclType.Dec3N, EPlugVDclSpace.Local3D, tangentVs);

        visual.IndexBuffer.Indices = indices;
        visual.VertexCount = stream.VertexCount = sources.Count;
        return true;
    }

    // Directions of U and V for +X, -X, +Y, -Y, +Z, -Z. V points up on walls, U x V is the normal like in the game's meshes.
    private static readonly (Vector3 U, Vector3 V)[] Sides =
    [
        (-Vector3.UnitZ, Vector3.UnitY), (Vector3.UnitZ, Vector3.UnitY),
        (Vector3.UnitX, -Vector3.UnitZ), (Vector3.UnitX, Vector3.UnitZ),
        (Vector3.UnitX, Vector3.UnitY), (-Vector3.UnitX, Vector3.UnitY),
    ];

    private static int GetSide(Vector3 normal)
    {
        var size = Vector3.Abs(normal);
        // slopes of 45° count as ground
        if (size.Y * 1.001f >= size.X && size.Y * 1.001f >= size.Z)
            return normal.Y >= 0 ? 2 : 3;
        return size.X >= size.Z ? (normal.X >= 0 ? 0 : 1) : (normal.Z >= 0 ? 4 : 5);
    }

    /// <summary>Three signed 10 bit values.</summary>
    private static int Pack(Vector3 v) => Pack(v.X) | (Pack(v.Y) << 10) | (Pack(v.Z) << 20);

    private static int Pack(float value) => (int)MathF.Round(Math.Clamp(value, -1, 1) * 511) & 0x3FF;

    /// <summary>One vertex attribute as it is stored in the file.</summary>
    private sealed record Channel(EPlugVDclType Type, EPlugVDclSpace Space, int Size, byte[] Data)
    {
        public static Channel Create<T>(EPlugVDclType type, EPlugVDclSpace space, T[] values) where T : unmanaged
        {
            var data = System.Runtime.InteropServices.MemoryMarshal.AsBytes(values.AsSpan()).ToArray();
            return new Channel(type, space, data.Length / values.Length, data);
        }

        public Channel Select(int[] vertices)
        {
            var data = new byte[vertices.Length * Size];
            for (var i = 0; i < vertices.Length; i++)
                Data.AsSpan(vertices[i] * Size, Size).CopyTo(data.AsSpan(i * Size));
            return this with { Data = data };
        }
    }

    // sorted by semantic, the game's meshes use the same order
    private static SortedDictionary<EPlugVDcl, Channel> ReadChannels(CPlugVertexStream stream) =>
        new((stream.DataDecls ?? []).ToDictionary(d => d.Semantic, d => new Channel(d.Type, d.Space, d.Data!.Length / stream.VertexCount, d.Data)));

    /// <summary>
    /// Removes the decoded vertices, so the unchanged data of the file is saved as it is. Otherwise every single value is
    /// written over it again, which takes most of the time in the browser.
    /// </summary>
    public static void KeepStoredVertices(IEnumerable<CPlugSolid2Model> meshes)
    {
        foreach (var stream in meshes.SelectMany(m => m.Visuals?.OfType<CPlugVisual>() ?? []).SelectMany(v => v.VertexStreams))
            if (stream.DataDecls?.All(d => d.Data is not null) == true)
                ClearDecoded(stream);
    }

    private static void ClearDecoded(CPlugVertexStream stream)
    {
        stream.Positions = stream.Positions2 = stream.Normals = stream.Normals2 = null;
        stream.TangentUs = stream.TangentUs2 = stream.TangentVs = stream.TangentVs2 = null;
        stream.BlendWeight = null;
        stream.BlendIndices = null;
        stream.UVs.Clear();
        stream.Colors.Clear();
    }

    private static void WriteChannels(CPlugVertexStream stream, SortedDictionary<EPlugVDcl, Channel> channels)
    {
        // the decoded values would be written over the data
        ClearDecoded(stream);

        // all channels share the buffer of the first one, the layout describes the uncompressed vertex
        var stride = channels.Values.Sum(c => GetVertexSize(c.Type));
        var offset = 0;
        var decls = new List<DataDecl>();
        foreach (var (semantic, channel) in channels)
        {
            decls.Add(new DataDecl
            {
                Flags1 = (uint)semantic | ((uint)channel.Type << 9) | ((uint)stride << 18) | ((uint)channel.Space << 28),
                Flags2 = (uint)offset << 2,
                Offset = (ushort)offset,
                VertexCount = stream.VertexCount,
                Data = channel.Data,
            });
            offset += GetVertexSize(channel.Type);
        }
        stream.DataDecls = [.. decls];
    }

    private static int GetVertexSize(EPlugVDclType type) => type switch
    {
        EPlugVDclType.Float2 or EPlugVDclType.Short4 or EPlugVDclType.Short4N or EPlugVDclType.UShort4N or EPlugVDclType.Half4 => 8,
        EPlugVDclType.Float3 => 12,
        EPlugVDclType.Float4 => 16,
        _ => 4,
    };
}
