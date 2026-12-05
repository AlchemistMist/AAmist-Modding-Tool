// Author: AAmistAI
using MistCore.Localisation;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace MistApp.Equipment;

internal partial class WearableAffixFilterWindow : Window
{
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    private const string OtherSlots = "other";
    private readonly Dictionary<string, CheckBox> _slots = new(Names);
    private AffixChoice[] _choices = [];
    private IGrouping<string, AffixChoice>[] _types = [];
    private int _columns = 1;
    private bool _updatingSlots;

    internal event Action<string, bool>? FilterChanged;

    internal WearableAffixFilterWindow()
    {
        InitializeComponent();
        foreach (var (code, name) in ArmourAssetWindow.Slots.Append((OtherSlots, "Other")))
        {
            var slot = new CheckBox { Content = name, IsChecked = true, Margin = new Thickness(0, 0, 8, 0) };
            if (code == OtherSlots) slot.ToolTip = UiText.Get("Equipment.AffixFilters.OtherSlotsHint");
            slot.Checked += SlotChanged;
            slot.Unchecked += SlotChanged;
            _slots.Add(code, slot);
            SlotFilters.Children.Insert(SlotFilters.Children.Count - 1, slot);
        }
        foreach (var list in new[] { Types, Cloth, Leather, Metal })
        {
            ScrollViewer.SetCanContentScroll(list, true);
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            VirtualizingPanel.SetIsVirtualizing(list, true);
            VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
            list.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "Theme.QuietListBoxItem");
        }
    }

    internal void SetStatus(string status) => CatalogueStatus.Text = status;

    internal void SetAffixes(IReadOnlyList<WearableAffixOption> affixes, HashSet<string> selected)
    {
        _choices = affixes.OrderBy(affix => affix.Name, Names)
            .Select(affix => new AffixChoice(affix, selected.Contains(affix.Name))).ToArray();
        UpdateVisibleAffixes();
    }

    private void ToggleAllSlots(object sender, RoutedEventArgs e)
    {
        _updatingSlots = true;
        foreach (var slot in _slots.Values) slot.IsChecked = AllSlots.IsChecked;
        _updatingSlots = false;
        UpdateVisibleAffixes();
    }

    private void SlotChanged(object sender, RoutedEventArgs e)
    {
        if (_updatingSlots) return;
        AllSlots.IsChecked = _slots.Values.All(slot => slot.IsChecked == true);
        UpdateVisibleAffixes();
    }

    private void UpdateVisibleAffixes()
    {
        var active = _slots.Where(pair => pair.Value.IsChecked == true).Select(pair => pair.Key).ToHashSet(Names);
        var visible = _choices.Where(choice => choice.Option.Slots.Any(slot =>
            active.Contains(_slots.ContainsKey(slot) ? slot : OtherSlots))).ToArray();
        var groups = visible.GroupBy(choice => choice.Type, Names).ToDictionary(group => group.Key, Names);
        SetMaterial(ClothGroup, Cloth, UiText.Get("Equipment.AffixFilters.ClothGroupHeader"));
        SetMaterial(LeatherGroup, Leather, UiText.Get("Equipment.AffixFilters.LeatherGroupHeader"));
        SetMaterial(MetalGroup, Metal, UiText.Get("Equipment.AffixFilters.MetalGroupHeader"));
        _types = groups.Values.OrderBy(group => group.Key, Names).ToArray();
        RenderTypeRows();
        ArmourAssetWindow.FindScroll(Types)?.ScrollToTop();
        SetStatus(UiText.Format("Equipment.AffixFilters.VisibleAffixCount", visible.Length, _choices.Length));

        void SetMaterial(Expander section, ListBox list, string name)
        {
            var choices = groups.Remove(name, out var group) ? group.ToArray() : [];
            section.Header = $"{name} ({choices.Length:N0})";
            list.ItemsSource = choices;
            ArmourAssetWindow.FindScroll(list)?.ScrollToTop();
        }
    }

    private void AffixListResized(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        var columns = Math.Max(1, (int)((e.NewSize.Width - 28) / 116));
        if (columns == _columns) return;
        _columns = columns;
        RenderTypeRows();
    }

    private void RenderTypeRows() => Types.ItemsSource = _types.SelectMany(group => group.Chunk(_columns)
        .Select(choices => new AffixGridRow(null, choices, _columns))
        .Prepend(new AffixGridRow(group.Key.ToUpperInvariant(), [], _columns))).ToArray();

    internal void ClearChecks()
    {
        foreach (var choice in _choices) choice.IsChecked = false;
    }

    private void AffixChecked(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: AffixChoice choice } check)
            FilterChanged?.Invoke(choice.Label, check.IsChecked == true);
    }

    private sealed record AffixGridRow(string? Heading, AffixChoice[] Choices, int Columns);

    private sealed class AffixChoice(WearableAffixOption option, bool isChecked) : INotifyPropertyChanged
    {
        public WearableAffixOption Option { get; } = option;
        public string Label => Option.Name;
        public string Type { get; } = ChrOriginalNames.AffixType(option.Name);
        public bool IsChecked
        {
            get => isChecked;
            set
            {
                if (isChecked == value) return;
                isChecked = value;
                PropertyChanged?.Invoke(this, new(nameof(IsChecked)));
            }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
