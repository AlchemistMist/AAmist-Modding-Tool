// Author: AAmistAI
using MistCore.Localisation;
using System.Windows.Controls;

namespace MistModules.Items.Layout;

public partial class ItemsView
{
    /// <summary>Choose and order columns for both search results and pinned items.</summary>
    public void SetListColumns(IReadOnlyList<string> columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        string[] available = ["Icon", "Id", "Name", "Level"];
        var requested = columns.Select(c => available.FirstOrDefault(a =>
            string.Equals(a, c, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException(UiText.Format("Items.UnknownItemListColumnError", c), nameof(columns))).ToList();
        if (requested.Count == 0 || requested.Distinct().Count() != requested.Count)
            throw new ArgumentException(UiText.Get("Items.InvalidItemListColumnSelectionError"), nameof(columns));
        foreach (var grid in new[] { Results, PinnedResults })
        {
            // Keep the original column instances so templates and bindings remain intact.
            if (grid.Tag is not Dictionary<string, DataGridColumn> catalog)
            {
                catalog = available.Zip(grid.Columns).ToDictionary(p => p.First, p => p.Second);
                grid.Tag = catalog;
            }
            grid.Columns.Clear();
            foreach (var name in requested) grid.Columns.Add(catalog[name]);
        }
    }
}
