using GBX.NET.Engines.GameData;
using TM_GenericMapping.Templating;

namespace TM_MappingTools.Model;

public enum EntityModelHandling
{
    /// <summary>Replace the entity model with a small cube. The game ignores it while the archetype resolves.</summary>
    Dummy,
    /// <summary>Write no entity model at all.</summary>
    Remove,
    Keep,
}

public static class ItemArchetypeAccess
{
    /// <summary>
    /// Lets the item load as another item. The game resolves <paramref name="archetypePath"/> relative to GameData,
    /// e.g. "Stadium\Items\Screen2x1.Item.Gbx", and uses that item's entity model instead of our own.
    /// </summary>
    public static void SetArchetype(CGameItemModel item, string archetypePath, EntityModelHandling handling)
    {
        if (item.ItemType == CGameItemModel.EItemType.Block)
            throw new InvalidOperationException("Custom blocks can't use an item as archetype.");

        // the archetype string is only written since version 2, version 7 is what the game writes today
        var chunk = item.Chunks.OfType<CGameItemModel.Chunk2E00201E>().FirstOrDefault()
            ?? item.CreateChunk<CGameItemModel.Chunk2E00201E>();
        if (chunk.Version < 7)
            chunk.Version = 7;

        item.ArchetypeFid = null;
        item.ArchetypeRef = archetypePath;

        if (handling == EntityModelHandling.Keep)
            return;

        // items from the ingame editor store their mesh in EntityModelEdition; EntityModel is only written without it
        item.EntityModelEdition = null;
        item.EntityModel = handling == EntityModelHandling.Dummy
            ? GbxTemplateLibrary.CreateCommonItemEntityModelItemTemplate().Value.EntityModel
            : null;
    }

    /// <summary>Forward slashes and a leading "GameData\" are accepted, the game wants backslashes relative to GameData.</summary>
    public static string NormalizePath(string path)
    {
        path = path.Trim().Trim('"').Replace('/', '\\').TrimStart('\\');
        const string gameData = "GameData\\";
        return path.StartsWith(gameData, StringComparison.OrdinalIgnoreCase) ? path[gameData.Length..] : path;
    }
}
