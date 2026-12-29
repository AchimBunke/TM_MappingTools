#:package TM_CSharpMapping@0.4.1-alpha.43

// Generates the vanilla item catalog used by the Item Archetype Editor. Run it again after a game update:
//   dotnet run --file tools/BuildVanillaItemCatalog.cs -- "<extracted GameData folder>" wwwroot/Assets
//
// vanilla-items.tsv:        GameData-relative item path, icon index in the atlas (-1 = none), waypoint type
// vanilla-item-icons.webp:  64x64 icons, IconColumns per row (must match VanillaItemCatalog.IconColumns)

using System.Security.Cryptography;
using GBX.NET;
using GBX.NET.Engines.GameData;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using TM_GenericMapping.Common;
using TM_GenericMapping.Items;

const int IconSize = 64;
const int IconColumns = 32;
string[] environments = ["Stadium", "RedIsland", "GreenCoast", "BlueBay", "WhiteShore"];

var gameData = args[0];
var outputFolder = args[1];
GbxExtensions.Setup();

var files = environments
    .SelectMany(e => Directory.EnumerateFiles(Path.Combine(gameData, e, "Items"), "*.Item.Gbx", SearchOption.AllDirectories))
    .ToArray();

var items = files
    .AsParallel().AsOrdered().WithDegreeOfParallelism(6)
    .Select(file =>
    {
        var item = Gbx.Parse<CGameItemModel>(file).Node;
        return (Path: Path.GetRelativePath(gameData, file).Replace('/', '\\'), item.WaypointType, Icon: ToImage(item));
    })
    .ToArray();

// <env>\Items\Stadium holds the Stadium items again with slightly different icon renders. They use the Stadium icon,
// which keeps the atlas small. Everything else is only stored once if identical.
var icons = new List<Image<Rgba32>>();
var indexByHash = new Dictionary<string, int>();
var indexByPath = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
foreach (var (path, _, icon) in items)
{
    var stadiumPath = path.Contains(@"\Items\Stadium\") ? @"Stadium\Items\" + Path.GetFileName(path) : path;
    if (indexByPath.TryGetValue(stadiumPath, out var index))
    {
        indexByPath[path] = index;
        continue;
    }
    index = -1;
    if (icon is not null)
    {
        var pixels = new byte[IconSize * IconSize * 4];
        icon.CopyPixelDataTo(pixels);
        var hash = Convert.ToHexString(SHA1.HashData(pixels));
        if (!indexByHash.TryGetValue(hash, out index))
        {
            index = icons.Count;
            icons.Add(icon);
            indexByHash[hash] = index;
        }
    }
    indexByPath[path] = index;
}

// environments keep their order (Stadium first), items are sorted by path
var lines = items
    .GroupBy(i => i.Path.Split('\\')[0])
    .SelectMany(g => g.OrderBy(i => i.Path, StringComparer.OrdinalIgnoreCase))
    .Select(i => $"{i.Path}\t{indexByPath[i.Path]}\t{i.WaypointType}")
    .ToList();

var rows = (icons.Count + IconColumns - 1) / IconColumns;
using var atlas = new Image<Rgba32>(IconColumns * IconSize, rows * IconSize);
atlas.Mutate(c =>
{
    for (int i = 0; i < icons.Count; i++)
        c.DrawImage(icons[i], new Point(i % IconColumns * IconSize, i / IconColumns * IconSize), 1f);
});
atlas.SaveAsWebp(Path.Combine(outputFolder, "vanilla-item-icons.webp"), new WebpEncoder { Quality = 80 });
File.WriteAllText(Path.Combine(outputFolder, "vanilla-items.tsv"), string.Join('\n', lines) + "\n");
Console.WriteLine($"{lines.Count} items, {icons.Count} icons, atlas {atlas.Width}x{atlas.Height}");

static Image<Rgba32>? ToImage(CGameItemModel item)
{
    var icon = item.Icon ?? IconCodec.DecodeWebP(item.IconWebP);
    if (icon is null)
        return null;

    // colors are premultiplied with alpha
    int width = icon.GetLength(0), height = icon.GetLength(1);
    var image = new Image<Rgba32>(width, height);
    for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            var c = icon[x, y];
            float scale = c.A > 0 ? 255f / c.A : 0;
            image[x, y] = new Rgba32(ToByte(c.R * scale), ToByte(c.G * scale), ToByte(c.B * scale), ToByte(c.A));
        }
    if (width != IconSize || height != IconSize)
        image.Mutate(c => c.Resize(IconSize, IconSize));
    return image;
}

static byte ToByte(float value) => (byte)Math.Clamp(MathF.Round(value), 0, 255);
