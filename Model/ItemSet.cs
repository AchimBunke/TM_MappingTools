using System.IO.Compression;
using GBX.NET.Engines.Plug;

namespace TM_MappingTools.Model;

/// <summary>One file of the zip. <see cref="Path"/> is relative to the zip, with forward slashes.</summary>
public sealed class ItemSetFile
{
    private static readonly string[] ItemExtensions = [".Item.Gbx", ".Block.Gbx"];

    public string Path { get; }
    public byte[] Bytes { get; }

    /// <summary>0 for files that are no item or block.</summary>
    public int ExtensionLength { get; }
    public bool IsItem => ExtensionLength > 0;

    public ItemSetFile(string path, byte[] bytes)
    {
        Path = path;
        Bytes = bytes;
        ExtensionLength = ItemExtensions.FirstOrDefault(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase))?.Length ?? 0;
    }

    public static List<ItemSetFile> ReadZip(Stream stream)
    {
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        var files = new List<ItemSetFile>();
        foreach (var entry in archive.Entries)
        {
            var path = entry.FullName.Replace('\\', '/').TrimStart('/');
            if (path.Length == 0 || path.EndsWith('/') || path.Split('/').Contains(".."))
                continue;
            using var entryStream = entry.Open();
            using var bytes = new MemoryStream();
            entryStream.CopyTo(bytes);
            files.Add(new ItemSetFile(path, bytes.ToArray()));
        }
        return files;
    }
}

/// <summary>One material of the item set, different spellings of the same link are combined.</summary>
public sealed class ItemSetMaterial
{
    public required string Link { get; init; }
    public HashSet<CPlugSurface.MaterialId> Physics { get; } = [];
    public int ItemCount { get; set; }
}

/// <summary>What the item set consists of, filled item by item.</summary>
public sealed class ItemSetContent
{
    /// <summary>Key: full material link.</summary>
    public SortedDictionary<string, ItemSetMaterial> Materials { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Surfaces of the separate collision shapes with the number of items using them.</summary>
    public SortedDictionary<string, (CPlugSurface.MaterialId Surface, int ItemCount)> Surfaces { get; } = [];

    /// <summary>Items that can't be read, with the reason.</summary>
    public List<string> Failed { get; } = [];

    /// <summary>Items without any replaceable material.</summary>
    public List<string> WithoutMaterials { get; } = [];
}
