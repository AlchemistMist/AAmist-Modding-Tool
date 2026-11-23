// Author: AAmistAI
using MistModules.Crafts.Services;
using MistUi.PromptContext;

namespace MistModules.Crafts.Layout;

public partial class CraftsView
{
    private void InstallPromptContext()
    {
        PromptContext.SetProvider(Results, DescribeSearch);
        PromptContext.SetProvider(PinnedResults, DescribeSearch);
        PromptContext.SetProvider(RecipePanel, DescribeDetail);
    }

    private static void DescribeSearch(PromptTarget target, PromptFields fields)
    {
        if (target.Data is not SearchRow { Row: var craft }) return;
        fields.AddValue("Recipe ID", craft.Id);
        fields.Add("Recipe", craft.Title);
        fields.Add("Recipe enabled", craft.Enabled);
        if (craft.ActabilityLimit is { } limit) fields.AddValue("Proficiency required", limit);
    }

    private void DescribeDetail(PromptTarget target, PromptFields fields)
    {
        if (_detail is not { } craft) return;
        if (craft.IsNew) fields.Add("State", "New recipe draft");
        else fields.AddValue("Recipe ID", craft.Id);
        fields.Add("Recipe", craft.Title);
        switch (target.Data)
        {
            case CraftField field:
                fields.Add("Table", field.Table);
                if (target.FindData<CraftRecordEditor>() is { } owner)
                {
                    fields.Add("Record", owner.Title);
                    fields.AddValue("Row ID", owner.RowId);
                }
                else if (field.Table == "skills")
                    fields.Add("Skill ID", SkillFields.FirstOrDefault(entry => entry.Name == "id")?.DisplayValue);
                fields.Add("Field", field.Name);
                fields.Add("Value", string.IsNullOrWhiteSpace(field.DisplayValue) ? "(empty)" : field.DisplayValue);
                if (field.IsDirty) fields.Add("Field state", "Unsaved value");
                break;
            case CraftRecordEditor editor:
                fields.Add("Record", editor.Title);
                fields.Add("Table", editor.Record.Table);
                fields.AddValue("Row ID", editor.RowId);
                foreach (var entry in editor.Fields.Take(12)) fields.Add(entry.Name, entry.DisplayValue);
                break;
            case OverviewItem item:
                AddOverview(fields, "Item", item);
                break;
            default:
                fields.Add("Costs", OverviewCosts);
                fields.Add("Requirements", OverviewProficiency);
                foreach (var product in OverviewProducts.Take(6)) AddOverview(fields, "Product", product);
                foreach (var material in OverviewMaterials.Take(8)) AddOverview(fields, "Material", material);
                if (OverviewProducts.Count > 6 || OverviewMaterials.Count > 8)
                    fields.Add("Recipe rows", $"{OverviewProducts.Count} products, {OverviewMaterials.Count} materials (summary)");
                break;
        }
    }

    private static void AddOverview(PromptFields fields, string label, OverviewItem item) =>
        fields.Add(label, $"{item.Name} ({item.ItemId}) {item.Count}");
}
