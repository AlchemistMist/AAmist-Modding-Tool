// Author: AAmistAI
using MistCore.Localisation;
using System.Windows.Controls;
using MistModules.Crafts.Services;

namespace MistModules.Crafts.Layout;

public sealed partial class EquipmentCraftingView
{
    private readonly ComboBox[] _equipmentFilters = Enumerable.Range(0, 3).Select(_ => new ComboBox
    { DisplayMemberPath = "Name", MinHeight = 28, Margin = new System.Windows.Thickness(0, 0, 0, 5), IsEnabled = false }).ToArray();
    private CraftCategoryFilter _equipmentCategories = new(A: 1), _appliedEquipmentCategories = new(A: 1);
    private CraftCategoryCatalog? _equipmentCatalog;
    private Task<CraftCategoryCatalog>? _equipmentCatalogTask;
    private Task<List<EquipmentSlotFilter>>? _slotCatalogTask;
    private bool _settingEquipmentCategories;

    private void AddEquipmentCategoryFilters(StackPanel parent)
    {
        for (var index = 0; index < _equipmentFilters.Length; index++)
        {
            var filter = _equipmentFilters[index];
            filter.ItemsSource = new[] { new CraftCategory(null, UiText.Format("Crafts.AllRecipeCategoriesAtLevel", "BCD"[index])) }; filter.SelectedIndex = 0;
            parent.Children.Add(filter);
            filter.SelectionChanged += (_, _) =>
            {
                if (!_settingEquipmentCategories && _equipmentCatalog is not null)
                    SetEquipmentCategories(new(1, (_equipmentFilters[0].SelectedItem as CraftCategory)?.Id,
                        (_equipmentFilters[1].SelectedItem as CraftCategory)?.Id, (_equipmentFilters[2].SelectedItem as CraftCategory)?.Id));
            };
        }
        _equipmentSlotFilter.ItemsSource = new[] { new EquipmentSlotFilter(null, UiText.Get("Crafts.AllEquipmentSlots")) }; _equipmentSlotFilter.SelectedIndex = 0;
        Loaded += async (_, _) => { try { await LoadEquipmentFilters(); } catch (Exception ex) { _status.Text = UiText.Format("Crafts.LoadEquipmentRecipeCategoriesFailed", ex.Message); } };
    }
    private async Task LoadEquipmentFilters()
    {
        if (_equipmentCatalog is not null) return;
        try
        {
            // Reuse Browse's category catalog without modifying indexes in the working database.
            _equipmentCatalogTask ??= Task.Run(() => _service.GetCategories(ensureIndexes: false));
            _slotCatalogTask ??= Task.Run(_service.GetEquipmentSlotFilters);
            var catalog = await _equipmentCatalogTask;
            var slots = await _slotCatalogTask;
            _equipmentSlotFilter.ItemsSource = slots; _equipmentSlotFilter.SelectedItem = slots.FirstOrDefault(s => s.Id == _pendingSlotId) ?? slots[0];
            _equipmentCatalog = catalog with { Paths = catalog.Paths.Where(p => p.Categories.A == 1).ToList() };
            SetEquipmentCategories(_equipmentCategories);
        }
        catch { _equipmentCatalogTask = null; _slotCatalogTask = null; throw; }
    }
    private void SetEquipmentCategories(CraftCategoryFilter selected)
    {
        if (_equipmentCatalog is null) return;
        selected = selected with { A = 1 };
        _settingEquipmentCategories = true;
        try
        {
            for (var level = 1; level <= 3; level++)
            {
                var options = _equipmentCatalog.GetOptions(level, selected);
                if (!options.Any(c => c.Id == selected.At(level))) selected = selected.With(level, null);
                var filter = _equipmentFilters[level - 1];
                filter.ToolTip = UiText.Format("Crafts.CharacterEquipmentRecipeCategoryHint", "ABCD"[level]);
                filter.ItemsSource = options; filter.SelectedItem = options.First(c => c.Id == selected.At(level)); filter.IsEnabled = true;
            }
            _equipmentCategories = selected;
        }
        finally { _settingEquipmentCategories = false; }
    }
}
