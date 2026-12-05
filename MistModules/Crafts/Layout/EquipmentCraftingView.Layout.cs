// Author: AAmistAI
using MistCore.Localisation;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using MistModules.Crafts.Services;

namespace MistModules.Crafts.Layout;

public sealed partial class EquipmentCraftingView
{
    private static readonly string[] ArmorSlots = ["head", "chest", "waist", "legs", "hands", "feet", "arms"];
    public sealed class SlotRow(string slot, string name, BitmapSource? icon, EquipmentCraftRow? recipe, long? itemId) : INotifyPropertyChanged
    {
        public string Slot { get; } = slot;
        public string Label => Title(Slot);
        public string Summary => ItemId is null ? Label + UiText.Get("Crafts.EmptyArmourSlotSuffix") : Label + " - " + Name;
        public string Name { get; } = name;
        public BitmapSource? Icon { get; } = icon;
        public EquipmentCraftRow? Recipe { get; } = recipe;
        public long? ItemId { get; } = itemId;
        private string _state = "";
        public string State { get => _state; set { _state = value; PropertyChanged?.Invoke(this, new(nameof(State))); } }
        public event PropertyChangedEventHandler? PropertyChanged;
    }
    private readonly ObservableCollection<SlotRow> _slotRows = [];
    private readonly ListBox _slotList = new() { ItemsSource = null, BorderThickness = new Thickness(0) };
    private readonly List<(Button Button, Func<bool> Enabled)> _actions = [];
    private readonly TextBlock _recipeMeta = new() { Margin = new Thickness(0, 4, 0, 0) };
    private readonly Image _productIcon = new() { Width = 48, Height = 48, Margin = new Thickness(0, 0, 12, 0) };
    private readonly TextBlock _budgetTarget = new(), _budgetCurrent = new(), _budgetDelta = new();
    private readonly TextBlock _costDetails = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _draftState = new(), _roughState = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 6) };
    private readonly DockPanel _editor = new() { Visibility = Visibility.Collapsed };
    private readonly StackPanel _empty = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 420 };
    private readonly Border _picker = new() { Visibility = Visibility.Collapsed, Padding = new Thickness(12), Margin = new Thickness(12, 0, 0, 0) };
    private readonly ColumnDefinition _pickerColumn = new() { Width = new GridLength(0) };
    private readonly TextBlock _pickerTitle = new() { FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) };
    private Button _useItem = null!;
    private bool _assigningSlot;
    private EquipmentCraftRow? _assignmentCandidate;
    private Button _assignRecipe = null!;
    private TabControl _navigation = null!;
    private readonly ColumnDefinition _navigatorColumn = new() { Width = new GridLength(300), MinWidth = 260 };
    private bool _changingSelection;
    private static string Title(string text) => CraftDisplayText.EquipmentSlot(text);
    private static TextBlock Label(string text) => new() { Text = text, Margin = new Thickness(0, 0, 0, 6), FontWeight = FontWeights.SemiBold };
    private Button ActionButton(string text, Action action, Func<bool>? enabled = null, string? tip = null)
    {
        var button = new Button { Content = text, MinHeight = 30, Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 6, 6), ToolTip = tip ?? text };
        button.Click += (_, _) => Run(action);
        if (enabled is not null) _actions.Add((button, enabled));
        ToolTipService.SetShowOnDisabled(button, true);
        return button;
    }
    private static Border Panel(UIElement child, Thickness? padding = null)
    {
        var panel = new Border { Child = child, Padding = padding ?? new Thickness(12), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1) };
        panel.SetResourceReference(Border.BackgroundProperty, "Theme.PanelBackground");
        panel.SetResourceReference(Border.BorderBrushProperty, "Theme.BorderSubtle");
        return panel;
    }
    private void BuildLayout(FrameworkElement itemContext)
    {
        var root = new Grid { Margin = new Thickness(12) };
        root.ColumnDefinitions.Add(_navigatorColumn);
        root.ColumnDefinitions.Add(new() { Width = new GridLength(12) });
        root.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star), MinWidth = 400 });
        root.ColumnDefinitions.Add(_pickerColumn);
        var split = new GridSplitter { Width = 6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Stretch, Margin = new Thickness(0, 32, 0, 0) };
        _searchSplitter = split; System.Windows.Controls.Panel.SetZIndex(split, 4); Grid.SetColumn(split, 1); root.Children.Add(split);
        _navigation = new TabControl { Template = NavigatorTemplate() }; System.Windows.Controls.Panel.SetZIndex(_navigation, 2); root.Children.Add(_navigation);
        _navigation.SizeChanged += (_, _) => { if (NavigatorContentVisibility == Visibility.Visible && _navigation.ActualWidth >= 260) { _lastSearchWidth = _navigation.ActualWidth; UpdateWorkspaceInsets(true); } };
        _searchToggle = new Button { Content = "<", Width = 26, Height = 26, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, ToolTip = UiText.Get("Crafts.HideRecipeSearchPanel") };
        _searchToggle.Click += (_, _) => { _navigatorCollapsed = !_navigatorCollapsed; SetNavigatorVisible(!_navigatorCollapsed); };
        Grid.SetColumnSpan(_searchToggle, 3); System.Windows.Controls.Panel.SetZIndex(_searchToggle, 5); root.Children.Add(_searchToggle);
        _navigation.SelectionChanged += (_, e) => { if (e.Source == _navigation) { if (NavigatorContentVisibility == Visibility.Collapsed) { _navigatorCollapsed = false; SetNavigatorVisible(true); } UpdateActions(); } };
        _navigation.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (NavigatorContentVisibility != Visibility.Collapsed) return;
            var node = e.OriginalSource as DependencyObject;
            while (node is not null && node is not TabItem) node = node is FrameworkContentElement content ? content.Parent : System.Windows.Media.VisualTreeHelper.GetParent(node);
            if (node is TabItem) { _navigatorCollapsed = false; SetNavigatorVisible(true); }
        };
        BuildRecipeNavigator(); BuildSetNavigator();
        var main = new Grid();
        _workTabs = new TabControl { Template = WorkspaceTemplate() }; Grid.SetColumnSpan(_workTabs, 3); root.Children.Add(_workTabs); UpdateWorkspaceInsets(true);
        _recipeTab = new TabItem { Header = UiText.Get("Crafts.EquipmentRecipeEditorTab"), Content = main }; _workTabs.Items.Add(_recipeTab);
        _workTabs.SelectionChanged += (_, e) =>
        {
            if (e.Source != _workTabs || _switchingWorkspace) return;
            try { foreach (var board in _setEditors.Values) board.Commit(); ClosePicker(); _lastWorkspaceTab = _workTabs.SelectedItem as TabItem; UpdateActions(); }
            catch (Exception ex) { _status.Text = ex.Message; _switchingWorkspace = true; _workTabs.SelectedItem = _lastWorkspaceTab; _switchingWorkspace = false; }
        };
        _workTabs.PreviewMouseDown += (_, _) => { foreach (var board in _setEditors.Values) { try { board.Commit(); } catch (Exception ex) { _status.Text = ex.Message; } } };
        _empty.Children.Add(new TextBlock { Text = UiText.Get("Crafts.ChooseEquipmentRecipe"), FontSize = 24, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        _empty.Children.Add(new TextBlock { Text = UiText.Get("Crafts.EquipmentRecipeSearchOrSetHint"), FontSize = 14, TextWrapping = TextWrapping.Wrap });
        main.Children.Add(_empty); main.Children.Add(_editor);
        BuildEditor(); BuildPicker(itemContext);
        var outer = new DockPanel();
        DockPanel.SetDock(_status, Dock.Bottom); outer.Children.Add(_status); outer.Children.Add(root); Content = outer;
        _status.Text = UiText.Get("Crafts.EquipmentRecipeDraftRetentionHint");
    }
    public sealed record RecipeSearchResult(EquipmentCraftRow Product, BitmapSource? Icon)
    {
        public long ItemId => Product.ItemId;
        public long CraftId => Product.CraftId;
        public long ProductRowId => Product.ProductRowId;
        public string Name => Product.Name;
    }
    private readonly ComboBox _equipmentSlotFilter = new() { DisplayMemberPath = "Name", MinHeight = 28, Margin = new Thickness(0, 0, 0, 8), ToolTip = UiText.Get("Crafts.EquipmentSlotSearchFilterHint") };
    private long? _appliedSlotId, _pendingSlotId;
    private void BuildPicker(FrameworkElement itemContext)
    {
        var panel = new DockPanel(); var top = new DockPanel(); DockPanel.SetDock(top, Dock.Top); panel.Children.Add(top);
        _pickerTitle.FontSize = 14; _pickerTitle.TextWrapping = TextWrapping.Wrap; _pickerTitle.Text = UiText.Get("Crafts.SelectEquipmentPieceForMaterialTarget");
        top.Children.Add(_pickerTitle);
        _useItem = ActionButton(UiText.Get("Crafts.AddSelectedEquipmentItem"), () => UseItem(_items.SelectedItemId!.Value), CanUseItem);
        DockPanel.SetDock(_useItem, Dock.Bottom); panel.Children.Add(_useItem); panel.Children.Add(itemContext);
        _itemsTab = new TabItem { Header = UiText.Get("Crafts.RecipeItemPickerTab"), Content = panel }; _navigation.Items.Add(_itemsTab);
        _items.ItemActivated += id => Run(() => { if (HasMaterialTarget()) UseItem(id); });
    }
    private TabItem _itemsTab = null!;
    private EquipmentSetEditor? ActiveSetEditor => (_workTabs?.SelectedItem as TabItem)?.Content as EquipmentSetEditor;
    private bool HasMaterialTarget() => _setPickAction is not null || ActiveSetEditor?.SelectedTargetName is not null || (_workTabs?.SelectedItem == _recipeTab && _current is not null);
    private bool CanUseItem() => _items.SelectedItemId is not null && HasMaterialTarget();
    private void UseItem(long id)
    {
        if (_setPickAction is { } pick) { pick(id); _setPickAction = null; }
        else if (ActiveSetEditor is { } board) board.AddMaterialToSelected(id);
        else if (_workTabs.SelectedItem == _recipeTab && _current is not null) AddMaterial(id);
        UpdateActions();
    }
    private void ShowItemsTab() { _navigatorCollapsed = false; SetNavigatorVisible(true); _navigation.SelectedItem = _itemsTab; }
    private SlotRow? SelectedSlot => _slotList.SelectedItem as SlotRow;
    private void OpenPicker(bool assigning) { _setPickAction = null; _assigningSlot = assigning; _pickerTitle.Text = assigning ? UiText.Format("Crafts.ChooseArmourSlotItem", SelectedSlot?.Label) : UiText.Get("Crafts.AddMaterialToRecipeHeading"); ShowItemsTab(); UpdateActions(); }
    private void ClosePicker() { _setPickAction = null; SetNavigatorVisible(!_navigatorCollapsed); _picker.Visibility = Visibility.Collapsed; _pickerColumn.Width = new GridLength(0); }
    private bool CurrentDirty() => _current is not null && _drafts.TryGetValue(_current.CraftId, out var draft) && !CraftService.SameSnapshot(draft.Original, draft.Original with { Records = draft.Records });
    private void UpdateActions()
    {
        if (_navigation is not null) _navigation.IsEnabled = !_busy;
        foreach (var (button, enabled) in _actions) button.IsEnabled = !_busy && enabled();
        _draftState.Text = CurrentDirty() ? UiText.Get("Crafts.UnsavedEquipmentRecipeChanges") : UiText.Get("Crafts.EquipmentRecipeSavedStatus");
        _draftState.SetResourceReference(TextBlock.ForegroundProperty, CurrentDirty() ? "Theme.Warning" : "Theme.TextDim");
        if (_assignRecipe is not null) _assignRecipe.Content = (_assignmentCandidate ?? _current) is { } candidate ? UiText.Format("Crafts.LinkEquipmentRecipeCandidate", candidate.CraftId, candidate.Name) : UiText.Get("Crafts.FindRecipeForSelectedArmourSlot");
        if (_useItem is not null)
        {
            var target = ActiveSetEditor?.SelectedTargetName ?? (_workTabs?.SelectedItem == _recipeTab ? _current?.Name : null);
            _useItem.Content = _setPickAction is not null ? UiText.Get("Crafts.UseSelectedEquipmentItem") : target is not null ? UiText.Get("Crafts.AddRecipeMaterial") : UiText.Get("Crafts.SelectArmourPieceCardFirst");
            _useItem.ToolTip = target is not null ? UiText.Format("Crafts.AddSelectedMaterialToEquipmentTargetHint", target) : UiText.Get("Crafts.SelectArmourPieceCardBeforeAddingMaterial");
            _pickerTitle.Text = _setPickAction is not null ? _pickerTitle.Text : target is not null ? UiText.Format("Crafts.CurrentEquipmentMaterialTarget", target) : UiText.Get("Crafts.SelectEquipmentPieceForMaterialTarget");
        }
        _roughState.Text = _setPicker.SelectedItem is null ? UiText.Get("Crafts.ChooseSetToRoughInFromChest") : RoughReady() ? UiText.Format("Crafts.ArmourSetChestTemplateReady", _set.Count - 1) : UiText.Get("Crafts.ArmourSetRoughInRecipeRequirements");
    }
    private bool RoughReady() => _setPicker.SelectedItem is EquipmentSet && _slotRows.Any(s => s.Slot == "chest" && s.Recipe is not null) && _set.Count > 1 && _slotRows.Where(s => s.ItemId is not null).All(s => s.Recipe is not null);
    private void ClearEditor() { _current = null; _materials.Clear(); _editor.Visibility = Visibility.Collapsed; _empty.Visibility = Visibility.Visible; ClosePicker(); }
    private void DiscardCurrent() { if (_current is not { } row) return; _drafts.Remove(row.CraftId); _current = null; Open(row); RefreshSlotBadges(); }
    private void ClearSlot()
    {
        if (_setPicker.SelectedItem is not EquipmentSet set || SelectedSlot is not { } slot) return;
        Commit(); Stash(); if (slot.ItemId is { } itemId) _sets.RemoveItem(set.Id, itemId); ClearEditor(); LoadSet();
        _status.Text = UiText.Format("Crafts.EquipmentSlotAssignmentCleared", slot.Label);
    }
    private void AssignOpenRecipe()
    {
        if ((_assignmentCandidate ?? _current) is not { } product || SelectedSlot is not { } slot || _setPicker.SelectedItem is not EquipmentSet set) return;
        if (slot.Slot != product.Slot || product.ArmorType is null) throw new InvalidOperationException(UiText.Get("Crafts.OpenRecipeMatchingSelectedArmourSlot"));
        _sets.AddItem(set.Id, product.ItemId); LoadSet();
    }
    private bool _settingSet, _settingBasis;
    private long? _loadedSetId;
    private int _loadedBasis = 2;
    private void ChangeSetSelection()
    {
        if (_settingSet) return;
        try
        {
            Commit(); Stash(); _assignmentCandidate = null; ClearEditor(); LoadSet();
            _loadedSetId = (_setPicker.SelectedItem as EquipmentSet)?.Id;
        }
        catch
        {
            _settingSet = true;
            _setPicker.SelectedItem = (_setPicker.ItemsSource as IEnumerable<EquipmentSet>)?.FirstOrDefault(s => s.Id == _loadedSetId);
            _settingSet = false; throw;
        }
    }
    private void ChangePriceBasis()
    {
        if (_settingBasis) return;
        try { ShowMaterials(); _loadedBasis = _basis.SelectedIndex; }
        catch { _settingBasis = true; _basis.SelectedIndex = _loadedBasis; _settingBasis = false; throw; }
    }
    private void OpenChestAndRoughIn()
    {
        var chest = _slotRows.First(s => s.Slot == "chest").Recipe!; Open(chest); _slotList.SelectedItem = _slotRows.First(s => s.Slot == "chest"); RoughIn();
    }
    private void RefreshSlotBadges()
    {
        foreach (var slot in _slotRows) slot.State = slot.ItemId is null ? UiText.Get("Crafts.ChooseEquipmentItem") : slot.Recipe is null ? UiText.Get("Crafts.EquipmentSlotRecipeNotLinked") : _drafts.TryGetValue(slot.Recipe.CraftId, out var draft) && !CraftService.SameSnapshot(draft.Original, draft.Original with { Records = draft.Records }) ? UiText.Get("Crafts.UnsavedEquipmentRecipeDraft") : UiText.Format("Crafts.EquipmentRecipeNumberHeading", slot.Recipe.CraftId);
    }
}
