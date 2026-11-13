// Author: AAmistAI
using System.Globalization;

namespace MistModules.Loot.Services;

public static class LootRates
{
    public static List<LootPreview> Preview(LootDetail detail, IReadOnlyList<LootRecord> records, IReadOnlyDictionary<long, LootItemInfo> items)
    {
        var entries = records.Where(r => r.Table == (detail.SelectItems ? "selective_item_effect_elems" : "loots")).ToList();
        var result = new List<LootPreview>();
        foreach (var row in entries.OrderBy(r => LootService.Number(r, "group")).ThenBy(r => LootService.Number(r, "id")))
        {
            long N(string field) => LootService.Number(row, field);
            var item = items.GetValueOrDefault(N("item_id")) ?? new("Missing item", null, 0);
            if (detail.SelectItems)
            {
                result.Add(new(N("item_id"), item.Name, item.Icon, $"{N("count")}x", "Player choice", "Selection", $"Grade {N("grade_id")}"));
                continue;
            }
            var group = N("group"); var weight = N("drop_rate");
            var gate = records.FirstOrDefault(r => r.Table == "loot_groups" && LootService.Number(r, "group_no") == group);
            var act = records.FirstOrDefault(r => r.Table == "loot_actability_groups" && LootService.Number(r, "loot_group_id") == group);
            var notes = new List<string>();
            double? percent;
            string mode;
            if (item.QuestId != 0 || group == 0)
            {
                percent = Math.Clamp(weight / 100000d, 0, 100); mode = "Independent";
                if (item.QuestId != 0) notes.Add($"Requires quest #{item.QuestId}; extra independent roll");
            }
            else if (gate is not null && act is not null)
            {
                var min = LootService.Number(act, "min_dice"); var max = LootService.Number(act, "max_dice");
                percent = min == max ? Math.Clamp(weight * (double)max / 100d, 0, 100) : null;
                mode = "Proficiency base";
                notes.Add("Proficiency multiplier unknown; group gate combination unresolved");
                notes.Add($"Gate {LootService.Number(gate, "drop_rate") / 100000d:0.####}%; dice {min}-{max}");
            }
            else
            {
                var sum = entries.Where(r => LootService.Number(r, "group") == group &&
                    (items.GetValueOrDefault(LootService.Number(r, "item_id"))?.QuestId ?? 0) == 0).Sum(r => (double)LootService.Number(r, "drop_rate"));
                percent = sum > 0 ? weight / sum * (gate is null ? 100 : Math.Clamp(LootService.Number(gate, "drop_rate") / 100000d, 0, 100)) : null;
                mode = gate is null ? "Weighted pick" : "Gated pick";
                if (gate is null) notes.Add("No group row; gate defaults to 100%");
                if (act is not null) notes.Add("Actability decorator ignored without a matching group row");
                if (sum <= 0) notes.Add("Group has no positive weights");
            }
            if (LootField.Format(row.Values.GetValueOrDefault("always_drop")) is "t" or "true" or "1") notes.Add("always_drop set; behavior unverified");
            var distribution = gate is null ? 0 : LootService.Number(gate, "item_grade_distribution_id");
            notes.Add(N("grade_id") != 0 ? $"Fixed grade {N("grade_id")}" + (distribution != 0 ? " overrides distribution" : "") : distribution != 0 ? $"Grade distribution #{distribution}" : "Grade 0");
            result.Add(new(N("item_id"), item.Name, item.Icon, N("min_amount") == N("max_amount") ? $"{N("min_amount")}x" : $"{N("min_amount")}-{N("max_amount")}x",
                percent is { } p ? p.ToString("0.######", CultureInfo.InvariantCulture) + "%" : "Unresolved", $"Group {group} - {mode}", string.Join("; ", notes)));
        }
        return result;
    }
}
