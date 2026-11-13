// Author: AAmistAI
using System.Windows.Controls;
using MistModules.Crafts.Services;

namespace MistModules.Crafts.Layout;

public partial class CraftsView
{
    private CraftCategoryCatalog? _categoryCatalog;
    private CraftCategoryFilter _appliedCategories = new();
    private bool _settingCategories;
    private ComboBox[] CategoryFilters => [CategoryAFilter, CategoryBFilter, CategoryCFilter, CategoryDFilter];

    private CraftCategoryFilter ReadCategories()
    {
        var filters = CategoryFilters;
        return new((filters[0].SelectedItem as CraftCategory)?.Id, (filters[1].SelectedItem as CraftCategory)?.Id,
            (filters[2].SelectedItem as CraftCategory)?.Id, (filters[3].SelectedItem as CraftCategory)?.Id);
    }

    private void CategoryFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_settingCategories && _categoryCatalog is not null) SetCategories(ReadCategories());
    }

    private void SetCategories(CraftCategoryFilter selected)
    {
        if (_categoryCatalog is null) return;
        selected = _categoryCatalog.Reconcile(selected);
        _settingCategories = true;
        try
        {
            var filters = CategoryFilters;
            for (var level = 0; level < filters.Length; level++)
            {
                var options = _categoryCatalog.GetOptions(level, selected);
                filters[level].ItemsSource = options;
                filters[level].SelectedItem = options.First(c => c.Id == selected.At(level));
            }
        }
        finally { _settingCategories = false; }
    }
}
