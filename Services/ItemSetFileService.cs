using Microsoft.AspNetCore.Components.Forms;
using TM_MappingTools.Model;
using TM_MappingTools.Utils;

namespace TM_MappingTools.Services;

/// <summary>Loads a zip with a folder structure of items.</summary>
public class ItemSetFileService : FileService
{
    public IReadOnlyList<ItemSetFile> ZipFiles { get; private set; } = [];

    public override void Clear()
    {
        ZipFiles = [];
        base.Clear();
    }

    public override async Task SetFileAsync(IBrowserFile file)
    {
        using var stream = new MemoryStream();
        using (var browserStream = file.OpenReadStream(FileHelper.MaxAllowedFileSize))
            await browserStream.CopyToAsync(stream);
        stream.Position = 0;

        List<ItemSetFile> files;
        try
        {
            files = ItemSetFile.ReadZip(stream);
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataException($"'{file.Name}' is not a valid zip file: {ex.Message}", ex);
        }
        if (!files.Any(f => f.IsItem))
            throw new InvalidDataException($"'{file.Name}' contains no .Item.Gbx or .Block.Gbx files.");

        ZipFiles = files;
        await base.SetFileAsync(file);
    }
}
