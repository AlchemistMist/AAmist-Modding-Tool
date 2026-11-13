// Author: AAmistAI
using System.Windows.Controls;
using MistModules.Items.Services;

namespace MistModules.Items.Layout;

public partial class ItemsView
{
    private ItemFilterCatalog? _filterCatalog;
    private bool _settingFilters;

    private void ItemFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_settingFilters && _filterCatalog is not null) UpdateItemFilters(sender == CategoryFilter);
    }

    private void UpdateItemFilters(bool categoryChanged = false)
    {
        if (_filterCatalog is null) return;
        int? type = TypeFilter.SelectedItem is ItemType { Id: >= 0 } t ? t.Id : null;
        long? category = CategoryFilter.SelectedItem is ItemCategory { Id: >= 0 } c ? c.Id : null;
        if (_filterCatalog.Count(type, category) == 0)
        {
            if (categoryChanged) type = null;
            else category = null;
        }
        if (_filterCatalog.Count(type) == 0) type = null;
        if (_filterCatalog.Count(category: category) == 0) category = null;
        _settingFilters = true;
        try
        {
            var types = _filterCatalog.GetTypes(category);
            var categories = _filterCatalog.GetCategories(type);
            TypeFilter.ItemsSource = types;
            CategoryFilter.ItemsSource = categories;
            TypeFilter.SelectedItem = types.First(t => t.Id == (type ?? -1));
            CategoryFilter.SelectedItem = categories.First(c => c.Id == (category ?? -1));
        }
        finally { _settingFilters = false; }
    }
}
