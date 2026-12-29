using GBX.NET;
using GBX.NET.Engines.GameData;
using TM_MappingTools.Services;

namespace TM_MappingTools.Model;

public static class ItemSetProcessor
{
    public static void Read(ItemSetFile file, GameMaterialCatalog catalog, ItemSetContent content)
    {
        try
        {
            ItemMaterialAccess.Read(Parse(file).Node, file.Path, catalog, content);
        }
        catch (Exception ex)
        {
            content.Failed.Add($"{file.Path}: {ex.Message}");
        }
    }

    /// <summary>Creates one item of the output set. The bytes are returned untouched if the mapping changes nothing.</summary>
    public static byte[] Convert(ItemSetFile file, ItemSetOutput output, GameMaterialCatalog catalog, List<string> warnings)
    {
        var gbx = Parse(file);
        var item = gbx.Node;
        var changed = ItemMaterialAccess.Replace(item, output, catalog, warnings);

        if (item.Name is { } name && output.MapName(name) is var newName && newName != name)
        {
            item.Name = newName;
            changed = true;
        }
        if (!changed)
            return file.Bytes;

        using var stream = new MemoryStream();
        gbx.Save(stream, new GbxWriteSettings { CloseStream = false });
        return stream.ToArray();
    }

    private static Gbx<CGameItemModel> Parse(ItemSetFile file) => Gbx.Parse<CGameItemModel>(new MemoryStream(file.Bytes));
}
