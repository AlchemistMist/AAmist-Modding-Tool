// Author: AAmistAI
using MistCore.Localisation;
using System.Globalization;
using System.Windows;
using System.Windows.Media.Imaging;
using MistModules.Contracts;
using MistModules.Crafts.Services;

namespace MistModules.Crafts.Layout;

public partial class CraftsView
{
    public sealed record OverviewItem(string Name, string ItemId, string Count, BitmapSource? Icon);
    public sealed record OverviewLootItem(LootPackEntry Entry, string ItemId, BitmapSource? Icon);
    private readonly Dictionary<long, CraftOverviewItem> _overviewItems = [];
    private readonly Dictionary<long, BitmapSource?> _overviewIcons = [];
    private readonly Dictionary<long, string> _overviewProficiencies = [];
    private (long Craft, long? Required)? _overviewBenchKey;
    private long? _overviewLootPackId;
    public List<OverviewItem> OverviewProducts { get; private set; } = [];
    public List<OverviewLootItem> OverviewLootItems { get; private set; } = [];
    public string OverviewLootHeading { get; private set; } = "";
    public string OverviewLootDescription { get; private set; } = "";
    public Visibility OverviewLootVisibility => _overviewLootPackId.HasValue ? Visibility.Visible : Visibility.Collapsed;
    public List<OverviewItem> OverviewMaterials { get; private set; } = [];
    public string OverviewCosts { get; private set; } = "";
    public string OverviewProficiency { get; private set; } = "";
    public string OverviewWorkbenches { get; private set; } = "";
    public Visibility OverviewVisibility => _detail is null ? Visibility.Collapsed : Visibility.Visible;

    private static string OverviewValue(CraftRecordEditor? editor, string name)
        => editor?.Fields.FirstOrDefault(f => f.Name == name)?.DisplayValue ?? UiText.Get("Crafts.RecipeValueUnavailable");
    private static long? OverviewId(CraftRecordEditor? editor, string name)
        => long.TryParse(OverviewValue(editor, name), out var id) && id > 0 ? id : null;

    private string GetEditorItemName(long id)
    {
        if (!_overviewItems.TryGetValue(id, out var item))
            _overviewItems[id] = item = _service.GetOverviewItem(id);
        return item.Name;
    }

    private void RefreshOverview(bool reloadLoot = false)
    {
        List<OverviewItem> Items(string table) => _editors.Where(e => e.Record.Table == table).OrderBy(e => e.RowId)
            .Select(e => MakeOverviewItem(OverviewId(e, "item_id"), OverviewValue(e, "item_id"),
                $"x{OverviewValue(e, "amount")}")).ToList();
        OverviewProducts = Items("craft_products");
        OverviewMaterials = Items("craft_materials");
        var craft = _editors.FirstOrDefault(e => e.Record.Table == "crafts");
        RefreshOverviewLoot(OverviewId(craft, "products_pack_id"), reloadLoot);
        var skillId = OverviewId(craft, "skill_id");
        var skill = _editors.FirstOrDefault(e => e.Record.Table == "skills" && OverviewId(e, "id") == skillId);
        var cost = OverviewValue(craft, "cost");
        if (long.TryParse(cost, out var copper) && copper >= 0)
            cost = copper >= 10000 ? $"{copper / 10000:N0}g {copper % 10000 / 100}s {copper % 100}c"
                : copper >= 100 ? $"{copper / 100}s {copper % 100}c" : $"{copper}c";
        OverviewCosts = UiText.Format("Crafts.RecipeCostsOverview", cost, OverviewValue(skill, "consume_lp"), OverviewValue(craft, "skill_id"));
        var proficiency = OverviewId(skill, "actability_group_id");
        var required = OverviewValue(craft, "actability_limit");
        if (long.TryParse(required, out var amount)) required = amount.ToString("N0", CultureInfo.CurrentUICulture);
        if (proficiency is { } proficiencyId)
        {
            if (!_overviewProficiencies.TryGetValue(proficiencyId, out var name))
                _overviewProficiencies[proficiencyId] = name = _service.GetOverviewProficiency(proficiencyId);
            OverviewProficiency = UiText.Format("Crafts.RecipeProficiencyOverviewWithId", name, proficiencyId, required);
        }
        else OverviewProficiency = UiText.Format("Crafts.RecipeProficiencyOverview", (skill is null ? UiText.Get("Crafts.RecipeValueUnavailable") : UiText.Get("Crafts.RecipeNoProficiency")), required);
        var key = (_detail?.Id ?? 0, OverviewId(craft, "req_doodad_id"));
        if (_detail is not null && _overviewBenchKey != key)
        {
            var benches = _service.GetOverviewWorkbenches(key.Item1, key.Item2);
            OverviewWorkbenches = benches.Count == 0 ? UiText.Get("Crafts.RecipeHasNoLinkedWorkbenches") : UiText.Get("Crafts.RecipeLinkedWorkbenchesPrefix") +
                string.Join("\n", benches.Select(b => UiText.Format("Crafts.RecipeWorkbenchNameWithSourceId", b.Name, b.Id)));
            _overviewBenchKey = key;
        }
        foreach (var property in new[] { nameof(OverviewProducts), nameof(OverviewMaterials), nameof(OverviewCosts),
            nameof(OverviewProficiency), nameof(OverviewWorkbenches), nameof(OverviewVisibility) })
            PropertyChanged?.Invoke(this, new(property));
    }

    private OverviewItem MakeOverviewItem(long? id, string itemIdLabel, string count)
    {
        CraftOverviewItem? item = null;
        if (id is { } itemId)
        {
            if (!_overviewItems.TryGetValue(itemId, out item))
                _overviewItems[itemId] = item = _service.GetOverviewItem(itemId);
        }
        return new(item?.Name ?? UiText.Get("Crafts.RecipeItemMissing"),
            UiText.Format("Crafts.RecipeItemIdLabel", itemIdLabel), count,
            item is null ? null : GetOverviewIcon(item.Id, item.IconFilename));
    }

    private BitmapSource? GetOverviewIcon(long itemId, string? filename)
    {
        if (!_overviewIcons.TryGetValue(itemId, out var icon))
        {
            try { icon = _iconFactory?.Invoke(filename); }
            catch (NotSupportedException) { }
            _overviewIcons[itemId] = icon;
        }
        return icon;
    }

    private void RefreshOverviewLoot(long? packId, bool force = false)
    {
        if (!force && _overviewLootPackId == packId) return;
        _overviewLootPackId = packId;
        OverviewLootHeading = "";
        OverviewLootDescription = "";
        OverviewLootItems = [];
        if (packId is { } id)
        {
            OverviewLootHeading = UiText.Format("Crafts.RecipeLootPackHeading", id);
            var pack = _service.GetOverviewLootPack(id);
            OverviewLootDescription = pack switch
            {
                null => UiText.Get("Crafts.RecipeLootPackMissing"),
                { Entries.Count: 0 } => UiText.Get("Crafts.RecipeLootPackEmpty"),
                _ => pack.Name
            };
            if (pack is not null)
                OverviewLootItems = pack.Entries.Select(entry => new OverviewLootItem(entry,
                    UiText.Format("Crafts.RecipeItemIdLabel", entry.ItemId),
                    GetOverviewIcon(entry.ItemId, entry.IconFilename))).ToList();
        }
        foreach (var property in new[] { nameof(OverviewLootHeading), nameof(OverviewLootDescription),
            nameof(OverviewLootItems), nameof(OverviewLootVisibility) })
            PropertyChanged?.Invoke(this, new(property));
    }
}
