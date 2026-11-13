// Author: AAmistAI
using System.Windows.Controls;
using MistModules.Crafts.Services;

namespace MistModules.Crafts.Layout;

/// <summary>Crafts owns its filters; a host can display this control in a shared search pane.</summary>
public partial class CraftingSkillFilters : UserControl
{
    private CraftCategoryCatalog? _catalog;
    private bool _setting;
    private ComboBox[] Categories => [CategoryA, CategoryB, CategoryC, CategoryD];
    public CraftingSkillFilters() => InitializeComponent();
    public void Initialize(CraftCategoryCatalog catalog, List<CraftingActability> actabilities)
    {
        _catalog = catalog; ActabilityFilter.ItemsSource = actabilities;
        Selected = new();
    }
    public CraftingSkillFilter Selected
    {
        get => new((ActabilityFilter.SelectedItem as CraftingActability)?.Id, ReadCategories());
        set
        {
            if (ActabilityFilter.ItemsSource is List<CraftingActability> options)
                ActabilityFilter.SelectedItem = options.FirstOrDefault(a => a.Id == value.Actability) ?? options[0];
            SetCategories(value.Categories ?? new());
        }
    }
    public CraftingSkillFilter Reconcile(CraftingSkillFilter selected) => selected with
    {
        Actability = ActabilityFilter.ItemsSource is List<CraftingActability> options && options.Any(a => a.Id == selected.Actability)
            ? selected.Actability : null,
        Categories = _catalog?.Reconcile(selected.Categories ?? new()) ?? new()
    };
    private CraftCategoryFilter ReadCategories() => new((CategoryA.SelectedItem as CraftCategory)?.Id,
        (CategoryB.SelectedItem as CraftCategory)?.Id, (CategoryC.SelectedItem as CraftCategory)?.Id, (CategoryD.SelectedItem as CraftCategory)?.Id);
    private void CategoryChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_setting && _catalog is not null) SetCategories(ReadCategories());
    }
    private void SetCategories(CraftCategoryFilter selected)
    {
        if (_catalog is null) return;
        selected = _catalog.Reconcile(selected); _setting = true;
        try
        {
            for (var level = 0; level < 4; level++)
            {
                var options = _catalog.GetOptions(level, selected);
                Categories[level].ItemsSource = options;
                Categories[level].SelectedItem = options.First(c => c.Id == selected.At(level));
            }
        }
        finally { _setting = false; }
    }
}
