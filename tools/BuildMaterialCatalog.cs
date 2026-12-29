// Generates wwwroot/Assets/game-materials.tsv: every linkable game material with its physics (surface id) and the mesh data it needs.
//   dotnet run --file tools/BuildMaterialCatalog.cs -- "<NadeoImporterMaterialLib.txt>" "<GameData>" wwwroot/Assets
// Columns: link, surface id (empty if the list has several for the same link), NadeoImporter names (comma separated, can be empty),
//   UV layout (TextureAndLightmap / Lightmap / Texture, empty if unknown), "color" if it uses vertex colors,
//   size of one texture repeat in meters (empty if unknown)
// GameData is the output of TM_PakExtract. Run both again after a game update.
// NadeoImporterMaterialLib.txt wins, materials missing there are read from the extracted .Material.Gbx files.
#:package TM_CSharpMapping@0.4.1-alpha.43
#:property PublishAot=false

using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using GBX.NET;
using GBX.NET.Engines.MwFoundations;
using GBX.NET.Engines.Plug;
using TM_GenericMapping.Common;
using TM_GenericMapping.Items.FbxGbxConversion.Serialization;

GbxExtensions.Setup();

const string extension = ".Material.Gbx";
string[] environments = ["Stadium256", "Stadium", "RedIsland", "GreenCoast", "BlueBay", "WhiteShore"];
string[] folders =
[
    .. environments.SelectMany(e =>
        new[] { $@"{e}\Media\Material", $@"{e}\Media\Material_BlockCustom", $@"{e}\Media\Modifier" }),
    @"Editors\MeshEditorMedia\Materials",
];

// Materials the extractor has no name for, their files are named by a hash of the name. Add new ones if they get reported below.
var hashedNames = new[] { "CliffEndsPxz", "GrassHill", "RoadVista", "RoadVistaToDeco", "TrackWallNoSkin" }
    .ToDictionary(n => HashFileName(n + extension));

// The shader decides which UV set is the lightmap, materials that take their texture from the world position have no texture UVs.
// The DUvLayer entries of the material lists are wrong for some of them (e.g. DecoCliff, ThemeRallyCastleWall).
var shaderLayouts = new Dictionary<string, string>
{
    ["Tech3_Block_TDSN_CubeOut"] = "TextureAndLightmap",
    ["Tech3_Block_TDSN_CubeOut_DispIn"] = "TextureAndLightmap",
    ["Tech3_Block_TDSN_CubeOut_DispIn_Parallax"] = "TextureAndLightmap",
    ["Tech3_Block_TDSNI_CubeOut"] = "TextureAndLightmap",
    ["Tech3_Block_TDiffABlend_SpecNorm_CubeOut"] = "TextureAndLightmap",
    ["Tech3 Block TDiff_Spec_Norm"] = "TextureAndLightmap",
    ["Tech3 Block TDiffA_Spec_Norm"] = "TextureAndLightmap",
    ["Tech3 Block TSelfIllum"] = "TextureAndLightmap",
    ["Tech3 Block PxzTDiff_Spec_Norm"] = "TextureAndLightmap",
    ["Tech3 Block PyPxzTDiffSpecNorm_PyX2Hx2"] = "TextureAndLightmap",
    ["Tech3 Block PyPxzTLayered"] = "TextureAndLightmap",
    ["Tech3 Block PyPxz_Ids_Tex"] = "TextureAndLightmap",
    ["Tech3 Block PyPxzDiff_Spec_Norm_LM1"] = "TextureAndLightmap",
    ["Tech3 Block PyPxzDiff_Spec_Norm"] = "Lightmap",
    ["Tech3 Block PyPxz_Ids"] = "Lightmap",
    ["Tech3 Block PyPxz_Hue"] = "Lightmap",
    ["Tech3 Block PDiff_Spec_Norm GrassX2"] = "Lightmap",
    ["Tech3 Block PxzDiff_Spec_Norm"] = "Lightmap",
    ["GlassBasic"] = "Lightmap",
    ["Tech3 Block DecalGeom"] = "Texture",
    ["Tech3_Block_DecalGeom_TOp_PyPxzDSN_X2"] = "Texture",
    ["Tech3 Block TAdd"] = "Texture",
    ["Tech3 Block TAddModCV"] = "Texture",
    ["Tech3 Block WaterWall"] = "Texture",
};
// These blend their textures by vertex color
var colorShaders = new[] { "Tech3 Block PyPxzTDiffSpecNorm_PyX2Hx2", "Tech3 Block DecalGeom", "Tech3_Block_DecalGeom_TOp_PyPxzDSN_X2" };

var importerMaterials = DMaterialLibraryParser.Parse(File.ReadAllText(args[0])).Materials.Values;
var coloredLinks = importerMaterials.Where(m => m.HasColor0).Select(m => m.LinkFull).ToHashSet(StringComparer.OrdinalIgnoreCase);
var measured = MeasureMeshes(args[1], environments);
var shaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

var rows = new SortedDictionary<string, (string Surface, List<string> Names)>(StringComparer.OrdinalIgnoreCase);
foreach (var material in importerMaterials)
{
    // Invisible_Dirt / Invisible_Grass / ... share one link, so that link has no physics of its own
    if (!rows.TryGetValue(material.LinkFull, out var row))
        rows[material.LinkFull] = (material.SurfaceIdValue, [material.Name]);
    else
        rows[material.LinkFull] = (row.Surface == material.SurfaceIdValue ? row.Surface : "", [.. row.Names, material.Name]);
}
var official = rows.Count;

int same = 0, failed = 0, unnamed = 0;
foreach (var folder in folders.Select(f => Path.Combine(args[1], f)).Where(Directory.Exists))
{
    foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
    {
        string name;
        if (file.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
        {
            name = Path.GetFileName(file)[..^extension.Length];
        }
        else if (hashedNames.TryGetValue(Path.GetFileName(file), out var hashedName))
        {
            name = hashedName;
        }
        else
        {
            if (Path.GetFileName(file) is { Length: 34 } hash && hash.All(char.IsAsciiHexDigit))
            {
                unnamed++;
                Console.WriteLine($"unknown name: {Path.GetRelativePath(args[1], file)}");
            }
            continue;
        }

        var link = Path.Combine(Path.GetRelativePath(args[1], Path.GetDirectoryName(file)!), name).Replace('/', '\\');
        if (FindShader(file) is { } shader)
            shaders[link] = shader;
        string surface;
        try
        {
            surface = Gbx.ParseNode<CPlugMaterial>(file).SurfaceId.ToString();
        }
        catch (Exception ex)
        {
            failed++;
            Console.WriteLine($"skipped {link}: {ex.Message}");
            continue;
        }

        if (!rows.TryGetValue(link, out var known))
            rows[link] = (surface, []);
        else if (known.Surface == surface)
            same++;
        else if (known.Surface.Length == 0)
            continue;
        else
            Console.WriteLine($"differs {link}: list {known.Surface}, file {surface} ({string.Join(",", known.Names)})");
    }
}

File.WriteAllText(Path.Combine(args[2], "game-materials.tsv"),
    string.Join('\n', rows.Select(r => $"{r.Key}\t{r.Value.Surface}\t{string.Join(',', r.Value.Names)}\t{GetLayout(r.Key)}\t{(UsesColors(r.Key) ? "color" : "")}\t{GetTextureSize(r.Key)}")) + "\n");
Console.WriteLine($"{rows.Count} materials, {official} from the list, {same} with the same physics in both, {failed} skipped, {unnamed} without a known name");
Console.WriteLine($"{rows.Keys.Count(l => GetLayout(l).Length > 0)} with a UV layout, {rows.Keys.Count(UsesColors)} with vertex colors, {measured.Count} used by game meshes");
foreach (var shader in shaders.Values.Distinct().Where(s => !shaderLayouts.ContainsKey(s)).Order())
    Console.WriteLine($"no UV layout for shader {shader}");
foreach (var (link, mesh) in measured.Where(m => rows.ContainsKey(m.Key) && GetLayout(m.Key) is { Length: > 0 } layout && (layout == "TextureAndLightmap") != (m.Value.UvSets >= 2)))
    Console.WriteLine($"check {link}: {GetLayout(link)}, but the game meshes have {mesh.UvSets} UV sets");

string GetLayout(string link)
{
    var layout = shaderLayouts.GetValueOrDefault(shaders.GetValueOrDefault(link, ""), "");
    // a few materials (flags) use a normal shader without lightmap
    return layout == "TextureAndLightmap" && measured.TryGetValue(link, out var mesh) && mesh.UvSets == 1 ? "Texture" : layout;
}

bool UsesColors(string link) => coloredLinks.Contains(link) || colorShaders.Contains(shaders.GetValueOrDefault(link, ""));

// Materials not used by the game's own meshes: size of the stadium material with the same name, else the usual size of the shader
string GetTextureSize(string link)
{
    if (GetLayout(link) != "TextureAndLightmap")
        return "";
    var size = Size(link) ?? Size(@"Stadium\Media\Material\" + link[(link.LastIndexOf('\\') + 1)..])
        ?? Median(shaders.Where(s => s.Value == shaders[link]).Select(s => Size(s.Key)).OfType<double>());
    if (size is not { } value)
        return "";
    // most textures repeat with the block grid, small deviations come from bent meshes
    var grid = Math.Pow(2, Math.Round(Math.Log2(value)));
    return (Math.Abs(value / grid - 1) < 0.08 ? grid : Math.Round(value, 2)).ToString(CultureInfo.InvariantCulture);

    double? Size(string l) => measured.TryGetValue(l, out var mesh) && mesh.UvSets >= 2 ? mesh.TextureSize : null;
}

static double? Median(IEnumerable<double> values) => values.Order().ToArray() is { Length: > 0 } sorted ? sorted[sorted.Length / 2] : null;

// The shader is the only .Shader/.Material file a material refers to
static string? FindShader(string file)
{
    var match = Regex.Match(Encoding.Latin1.GetString(File.ReadAllBytes(file)), @"([\w\- ()+]{3,90})\.(?:Shader|Material|MaterialModel)\.gbx", RegexOptions.IgnoreCase);
    return match.Success ? match.Groups[1].Value.Trim() : null;
}

// UV sets and texture size of all materials used by the prefabs of the game
static Dictionary<string, (int UvSets, double? TextureSize)> MeasureMeshes(string gameData, string[] environments)
{
    var found = new ConcurrentDictionary<string, ConcurrentBag<(int UvSets, double Size)>>(StringComparer.OrdinalIgnoreCase);
    foreach (var environment in environments)
    {
        var folder = Path.Combine(gameData, environment, "Media", "Prefab");
        if (!Directory.Exists(folder))
            continue;
        Parallel.ForEach(Directory.EnumerateFiles(folder, "*.Prefab.Gbx", SearchOption.AllDirectories), file =>
        {
            foreach (var mesh in GetMeshes(Gbx.ParseNode<CPlugPrefab>(file)))
                foreach (var geom in mesh.ShadedGeoms ?? [])
                    if (mesh.Visuals?[geom.VisualIndex] is CPlugVisualIndexedTriangles visual
                        && geom.MaterialIndex < mesh.Materials?.Count
                        && mesh.Materials.Get(geom.MaterialIndex)?.File?.FilePath is { } path
                        && visual.VertexStreams.FirstOrDefault() is { } stream)
                        found.GetOrAdd(GetLink(path, environment), _ => []).Add((stream.UVs.Count, GetSize(visual, stream)));
        });
    }
    return found.ToDictionary(f => f.Key, f => (
        f.Value.CountBy(m => m.UvSets).MaxBy(c => c.Value).Key,
        Median(f.Value.Select(m => m.Size).Where(s => s > 0))), StringComparer.OrdinalIgnoreCase);

    static IEnumerable<CPlugSolid2Model> GetMeshes(CMwNod? node) => node switch
    {
        CPlugPrefab prefab => prefab.Ents.SelectMany(e => GetMeshes(e.Model)),
        CPlugStaticObjectModel { Mesh: { } mesh } => [mesh],
        CPlugDynaObjectModel { Mesh: { } mesh } => [mesh],
        _ => [],
    };

    // paths can be relative to the media folder of the prefab
    string GetLink(string path, string environment)
    {
        path = path.Replace('/', '\\');
        if (path.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            path = path[..^extension.Length];
        foreach (var name in environments)
            if (path.LastIndexOf($@"{name}\Media\", StringComparison.OrdinalIgnoreCase) is >= 0 and var start)
                return path[start..];
        var folder = new[] { @"Material\", @"Modifier\", @"Material_BlockCustom\" }.Max(f => path.LastIndexOf(f, StringComparison.OrdinalIgnoreCase));
        return $@"{environment}\Media\{path[Math.Max(folder, 0)..]}";
    }

    // Meters per texture repeat: compares the area of the mesh with its area on the texture
    static double GetSize(CPlugVisualIndexedTriangles visual, CPlugVertexStream stream)
    {
        if (stream.UVs.Count == 0 || stream.Positions is not { } positions || visual.IndexBuffer?.Indices is not { } indices)
            return 0;
        double area = 0, uvArea = 0;
        for (var i = 0; i + 2 < indices.Length; i += 3)
        {
            var (a, b, c) = (indices[i], indices[i + 1], indices[i + 2]);
            area += Vector3.Cross(positions[b] - positions[a], positions[c] - positions[a]).Length();
            var (ab, ac) = (stream.UVs[0][b] - stream.UVs[0][a], stream.UVs[0][c] - stream.UVs[0][a]);
            uvArea += Math.Abs(ab.X * ac.Y - ab.Y * ac.X);
        }
        return area > 2 && uvArea > 1e-6 ? Math.Sqrt(area / uvArea) : 0;
    }
}

// Name of a file inside a .pak: length and MD5 of the lower case name, with swapped hex digits
static string HashFileName(string name)
{
    var bytes = Encoding.UTF8.GetBytes(name.ToLowerInvariant());
    var hex = Convert.ToHexString([(byte)bytes.Length, .. MD5.HashData(bytes)]);
    return string.Concat(hex.Chunk(2).Select(c => $"{c[1]}{c[0]}"));
}
