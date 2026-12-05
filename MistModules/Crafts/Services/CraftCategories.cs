// Author: AAmistAI
using MistCore.Localisation;
namespace MistModules.Crafts.Services;

// Null selects all; -1 selects recipes without a category at this level.
public sealed record CraftCategoryFilter(long? A = null, long? B = null, long? C = null, long? D = null)
{
    public long? At(int level) => level switch { 0 => A, 1 => B, 2 => C, 3 => D, _ => throw new ArgumentOutOfRangeException(nameof(level)) };
    public CraftCategoryFilter With(int level, long? id) => level switch
    {
        0 => this with { A = id }, 1 => this with { B = id },
        2 => this with { C = id }, 3 => this with { D = id },
        _ => throw new ArgumentOutOfRangeException(nameof(level))
    };
    public bool Matches(CraftCategoryFilter path, int levels = 4) => Enumerable.Range(0, levels)
        .All(level => At(level) is not { } id || (id == -1 ? path.At(level) is null : path.At(level) == id));
}

public sealed record CraftCategory(long? Id, string Name);
public sealed record CraftCategoryPath(CraftCategoryFilter Categories, long Count);
public sealed record CraftCategoryCatalog(List<List<CraftCategory>> Levels, List<CraftCategoryPath> Paths)
{
    public List<CraftCategory> GetOptions(int level, CraftCategoryFilter selected)
    {
        var paths = Paths.Where(p => selected.Matches(p.Categories, level)).ToList();
        long Count(long? id) => paths.Where(p => id is null || (id == -1 ? p.Categories.At(level) is null : p.Categories.At(level) == id)).Sum(p => p.Count);
        var options = new List<CraftCategory> { new(null, UiText.Format("Crafts.RecipeCategoryLevelCount", "ABCD"[level], Count(null))) };
        if (Count(-1) > 0) options.Add(new(-1, UiText.Format("Crafts.UnlistedRecipeCategoryCount", Count(-1))));
        options.AddRange(Levels[level].Where(c => Count(c.Id) > 0).Select(c => c with { Name = UiText.Format("Crafts.NamedRecipeCategoryCount", c.Name, Count(c.Id)) }));
        return options;
    }

    public CraftCategoryFilter Reconcile(CraftCategoryFilter selected)
    {
        for (var level = 0; level < 4; level++)
            if (!GetOptions(level, selected).Any(c => c.Id == selected.At(level))) selected = selected.With(level, null);
        return selected;
    }
}
