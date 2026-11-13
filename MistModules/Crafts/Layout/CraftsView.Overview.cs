// Author: AAmistAI
using System.Globalization;
using System.Windows;
using System.Windows.Media.Imaging;
using MistModules.Crafts.Services;

namespace MistModules.Crafts.Layout;

public partial class CraftsView
{
    public sealed record OverviewItem(string Name, string ItemId, string Count, BitmapSource? Icon);
    private readonly Dictionary<long, CraftOverviewItem> _overviewItems = [];
    private readonly Dictionary<long, BitmapSource?> _overviewIcons = [];
    private readonly Dictionary<long, string> _overviewProficiencies = [];
    private (long Craft, long? Required)? _overviewBenchKey;
    public List<OverviewItem> OverviewProducts { get; private set; } = [];
    public List<OverviewItem> OverviewMaterials { get; private set; } = [];
    public string OverviewCosts { get; private set; } = "";
    public string OverviewProficiency { get; private set; } = "";
    public string OverviewWorkbenches { get; private set; } = "";
    public Visibility OverviewVisibility => _detail is null ? Visibility.Collapsed : Visibility.Visible;

    private static string OverviewValue(CraftRecordEditor? editor, string name)
        => editor?.Fields.FirstOrDefault(f => f.Name == name)?.DisplayValue ?? "Unavailable";
    private static long? OverviewId(CraftRecordEditor? editor, string name)
        => long.TryParse(OverviewValue(editor, name), out var id) && id > 0 ? id : null;

    private string GetEditorItemName(long id)
    {
        if (!_overviewItems.TryGetValue(id, out var item))
            _overviewItems[id] = item = _service.GetOverviewItem(id);
        return item.Name;
    }

    private void RefreshOverview()
    {
        List<OverviewItem> Items(string table) => _editors.Where(e => e.Record.Table == table).OrderBy(e => e.RowId)
            .Select(e =>
            {
                var id = OverviewId(e, "item_id");
                CraftOverviewItem? item = null;
                BitmapSource? icon = null;
                if (id is { } itemId)
                {
                    if (!_overviewItems.TryGetValue(itemId, out item))
                        _overviewItems[itemId] = item = _service.GetOverviewItem(itemId);
                    if (!_overviewIcons.TryGetValue(itemId, out icon))
                    {
                        try { icon = _iconFactory?.Invoke(item.IconFilename); }
                        catch (NotSupportedException) { }
                        _overviewIcons[itemId] = icon;
                    }
                }
                return new OverviewItem(item?.Name ?? "Missing item", $"Item ID: {OverviewValue(e, "item_id")}",
                    $"x{OverviewValue(e, "amount")}", icon);
            }).ToList();
        OverviewProducts = Items("craft_products");
        OverviewMaterials = Items("craft_materials");
        var craft = _editors.FirstOrDefault(e => e.Record.Table == "crafts");
        var skillId = OverviewId(craft, "skill_id");
        var skill = _editors.FirstOrDefault(e => e.Record.Table == "skills" && OverviewId(e, "id") == skillId);
        var cost = OverviewValue(craft, "cost");
        if (long.TryParse(cost, out var copper) && copper >= 0)
            cost = copper >= 10000 ? $"{copper / 10000:N0}g {copper % 10000 / 100}s {copper % 100}c"
                : copper >= 100 ? $"{copper / 100}s {copper % 100}c" : $"{copper}c";
        OverviewCosts = $"Cost: {cost}   |   Labor: {OverviewValue(skill, "consume_lp")}   |   Skill ID: {OverviewValue(craft, "skill_id")}";
        var proficiency = OverviewId(skill, "actability_group_id");
        var required = OverviewValue(craft, "actability_limit");
        if (long.TryParse(required, out var amount)) required = amount.ToString("N0", CultureInfo.CurrentCulture);
        if (proficiency is { } proficiencyId)
        {
            if (!_overviewProficiencies.TryGetValue(proficiencyId, out var name))
                _overviewProficiencies[proficiencyId] = name = _service.GetOverviewProficiency(proficiencyId);
            OverviewProficiency = $"Proficiency: {name} (ID: {proficiencyId})   |   Required: {required}";
        }
        else OverviewProficiency = $"Proficiency: {(skill is null ? "Unavailable" : "None")}   |   Required: {required}";
        var key = (_detail?.Id ?? 0, OverviewId(craft, "req_doodad_id"));
        if (_detail is not null && _overviewBenchKey != key)
        {
            var benches = _service.GetOverviewWorkbenches(key.Item1, key.Item2);
            OverviewWorkbenches = benches.Count == 0 ? "Workbenches: None linked" : "Workbenches:\n" +
                string.Join("\n", benches.Select(b => $"{b.Name} (doodad_almighty ID: {b.Id})"));
            _overviewBenchKey = key;
        }
        foreach (var property in new[] { nameof(OverviewProducts), nameof(OverviewMaterials), nameof(OverviewCosts),
            nameof(OverviewProficiency), nameof(OverviewWorkbenches), nameof(OverviewVisibility) })
            PropertyChanged?.Invoke(this, new(property));
    }
}
