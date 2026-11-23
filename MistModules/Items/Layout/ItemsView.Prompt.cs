// Author: AAmistAI
using MistModules.Items.Services;
using MistUi.PromptContext;

namespace MistModules.Items.Layout;

public partial class ItemsView
{
    private void InstallPromptContext()
    {
        PromptContext.SetProvider(SearchText, (_, fields) =>
        {
            fields.Add("Search text", string.IsNullOrWhiteSpace(SearchText.Text) ? "(empty)" : SearchText.Text);
            if (_hasSearched && !string.Equals(SearchText.Text, _query, StringComparison.Ordinal))
                fields.Add("Last submitted query", string.IsNullOrWhiteSpace(_query) ? "(empty)" : _query);
        });
        PromptContext.SetProvider(Results, DescribeSearch);
        PromptContext.SetProvider(PinnedResults, DescribeSearch);
        PromptContext.SetProvider(DetailPanel, DescribeDetail);
    }

    private static void DescribeSearch(PromptTarget target, PromptFields fields)
    {
        if (target.Data is not SearchRow { Row: var item }) return;
        fields.AddValue("Item ID", item.Id);
        fields.Add("Item", item.Name);
        fields.AddValue("Level", item.Level);
        fields.AddValue("Category ID", item.CategoryId);
        fields.AddValue("Implementation ID", item.ImplId);
        fields.Add("Icon", item.IconFilename);
    }

    private void DescribeDetail(PromptTarget target, PromptFields fields)
    {
        if (_detail is not { } item) return;
        fields.AddValue("Item ID", item.Id);
        fields.Add("Item", item.Name);
        if (target.Data is ItemField field)
        {
            fields.Add("Table", field.Table);
            fields.Add("Record", field.RecordKey);
            fields.Add("Field", field.Name);
            fields.Add("Value", string.IsNullOrWhiteSpace(field.DisplayValue) ? "(empty)" : field.DisplayValue);
            if (field.IsDirty) fields.Add("State", "Unsaved value");
        }
        if (target.Data is ItemAsset asset)
        {
            fields.AddValue("Asset ID", asset.Id);
            fields.Add("Asset file", asset.Filename);
        }
        if (target.Data is ItemReference reference)
        {
            fields.Add("Reference", reference.Title);
            fields.Add("Table", reference.Table);
            foreach (var entry in reference.Fields.Take(10)) fields.Add(entry.Name, entry.Value);
        }
        if (target.Data is ReferenceValue value) fields.Add(value.Name, value.Value);
    }
}
