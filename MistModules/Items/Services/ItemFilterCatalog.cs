// Author: AAmistAI
namespace MistModules.Items.Services;

public sealed record ItemFilterCount(int TypeId, long CategoryId, long Count);
public sealed record ItemFilterCatalog(List<ItemCategory> Categories, List<ItemType> Types, List<ItemFilterCount> Counts)
{
    public long Count(int? type = null, long? category = null) => Counts
        .Where(c => (type is null || c.TypeId == type) && (category is null || c.CategoryId == category)).Sum(c => c.Count);

    public List<ItemType> GetTypes(long? category) => new[] { new ItemType(-1, $"All item types ({Count(category: category):N0})", null, null) }
        .Concat(Types.Where(t => Count(t.Id, category) > 0)
            .Select(t => t with { Name = $"{t.Name} ({Count(t.Id, category):N0})" })).ToList();

    public List<ItemCategory> GetCategories(int? type) => new[] { new ItemCategory(-1, $"All categories ({Count(type):N0})") }
        .Concat(Categories.Where(c => Count(type, c.Id) > 0)
            .Select(c => c with { Name = $"{c.Name} ({Count(type, c.Id):N0})" })).ToList();
}
