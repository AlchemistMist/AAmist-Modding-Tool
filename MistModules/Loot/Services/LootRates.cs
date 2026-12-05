// Author: AAmistAI
using MistCore.Localisation;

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
            var item = items.GetValueOrDefault(N("item_id")) ?? new(UiText.Get("Loot.PreviewMissingItem"), null, 0);
            if (detail.SelectItems)
            {
                result.Add(new(N("item_id"), item.Name, item.Icon, UiText.Format("Loot.PreviewAmount", N("count")), UiText.Get("Loot.PreviewPlayerChoice"), UiText.Get("Loot.PreviewSelection"), UiText.Format("Loot.PreviewGrade", N("grade_id"))));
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
                percent = Math.Clamp(weight / 100000d, 0, 100); mode = UiText.Get("Loot.PreviewIndependentRoll");
                if (item.QuestId != 0) notes.Add(UiText.Format("Loot.PreviewQuestRequirement", item.QuestId));
            }
            else if (gate is not null && act is not null)
            {
                var min = LootService.Number(act, "min_dice"); var max = LootService.Number(act, "max_dice");
                percent = min == max ? Math.Clamp(weight * (double)max / 100d, 0, 100) : null;
                mode = UiText.Get("Loot.PreviewProficiencyBase");
                notes.Add(UiText.Get("Loot.PreviewUnresolvedProficiency"));
                notes.Add(UiText.Format("Loot.PreviewGateAndDice", LootService.Number(gate, "drop_rate") / 100000d, min, max));
            }
            else
            {
                var sum = entries.Where(r => LootService.Number(r, "group") == group &&
                    (items.GetValueOrDefault(LootService.Number(r, "item_id"))?.QuestId ?? 0) == 0).Sum(r => (double)LootService.Number(r, "drop_rate"));
                percent = sum > 0 ? weight / sum * (gate is null ? 100 : Math.Clamp(LootService.Number(gate, "drop_rate") / 100000d, 0, 100)) : null;
                mode = gate is null ? UiText.Get("Loot.PreviewWeightedPick") : UiText.Get("Loot.PreviewGatedPick");
                if (gate is null) notes.Add(UiText.Get("Loot.PreviewDefaultGroupGate"));
                if (act is not null) notes.Add(UiText.Get("Loot.PreviewIgnoredProficiency"));
                if (sum <= 0) notes.Add(UiText.Get("Loot.PreviewNoPositiveWeights"));
            }
            if (LootField.Format(row.Values.GetValueOrDefault("always_drop")) is "t" or "true" or "1") notes.Add(UiText.Get("Loot.PreviewUnverifiedAlwaysDrop"));
            var distribution = gate is null ? 0 : LootService.Number(gate, "item_grade_distribution_id");
            notes.Add(N("grade_id") != 0 ? UiText.Format(distribution != 0 ? "Loot.PreviewFixedGradeOverride" : "Loot.PreviewFixedGrade", N("grade_id")) : distribution != 0 ? UiText.Format("Loot.PreviewGradeDistribution", distribution) : UiText.Format("Loot.PreviewGrade", 0));
            result.Add(new(N("item_id"), item.Name, item.Icon, N("min_amount") == N("max_amount") ? UiText.Format("Loot.PreviewAmount", N("min_amount")) : UiText.Format("Loot.PreviewAmountRange", N("min_amount"), N("max_amount")),
                percent is { } p ? UiText.Format("Loot.PreviewPercent", p) : UiText.Get("Loot.PreviewUnresolvedChance"), UiText.Format("Loot.PreviewGroupMode", group, mode), string.Join("; ", notes)));
        }
        return result;
    }
}
