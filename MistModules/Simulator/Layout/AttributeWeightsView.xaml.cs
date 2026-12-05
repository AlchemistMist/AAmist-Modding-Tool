// Author: AAmistAI
using MistCore.Localisation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Collections.ObjectModel;
using System.Windows.Media;
using System.Windows.Shapes;
using MistCore.Db.Game;
using MistModules.Simulator.Services;
namespace MistModules.Simulator.Layout;
public partial class AttributeWeightsView : UserControl
{
    private readonly AttributeWeightsService _source;
    private AttributeWeightsData? _data;
    private readonly ObservableCollection<AttributeWeight> _rows = [];
    private List<AttributeWeight> _filtered = [];
    private readonly List<ToggleButton> _filters = [];
    private readonly List<ToggleButton> _ratioFilters = [];
    private bool _clearingRatios, _settingFormula;
    public AttributeWeightsView(GameDatabase database)
    {
        InitializeComponent();
        _source = new(database);
        Weights.ItemsSource = _rows;
        foreach (var (name, attribute) in new[] { (UiText.Get("Simulator.StrengthAbbreviation"), "Strength"), (UiText.Get("Simulator.DexterityAbbreviation"), "Dexterity"), (UiText.Get("Simulator.StaminaAbbreviation"), "Stamina"), (UiText.Get("Simulator.IntelligenceAbbreviation"), "Intelligence"), (UiText.Get("Simulator.SpiritAbbreviation"), "Spirit") })
        {
            var button = new ToggleButton { Content = UiText.Get($"Simulator.{attribute}Abbreviation"), Margin = new Thickness(0, 4, 8, 4), Style = (Style)FindResource("AttributeFilter") };
            button.SetResourceReference(Control.ForegroundProperty, $"Theme.Attribute.{attribute}");
            button.Checked += Filter_Changed; button.Unchecked += Filter_Changed;
            _filters.Add(button); Filters.Children.Add(button);
        }
        Weights.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(Scrolled));
        Loaded += Load;
    }
    private async void Load(object sender, RoutedEventArgs e)
    {
        if (_data != null) return;
        try
        {
            Status.Text = UiText.Get("Simulator.LoadingWeightsStatus");
            _data = await Task.Run(_source.Load);
            SetFormulaFields();
            FormulaSettings.IsEnabled = true;
            Slots.ItemsSource = _data.Slots; Grade.ItemsSource = _data.Grades;
            Slots.SelectedIndex = 0; Grade.SelectedIndex = 0;
            BuildRatioFilters();
            Filter(); Status.Text = UiText.Get("Simulator.ChooseSlotAndWeightHint");
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }
    private void Filter_Changed(object sender, RoutedEventArgs e) => Filter();
    private void Filter()
    {
        if (_data == null) return;
        var selectedRatios = _ratioFilters.Where(b => b.IsChecked == true).Select(b => (string)b.Tag).ToHashSet();
        var id = (Weights.SelectedItem as AttributeWeight)?.Id;
        _filtered = _data.Weights.Where(w => Enumerable.Range(0, 5).All(i => _filters[i].IsChecked != true || w.Values[i] > 0)
            && (selectedRatios.Count == 0 || selectedRatios.Contains(w.RatioKey))).ToList();
        _rows.Clear(); More();
        Weights.SelectedItem = _rows.FirstOrDefault(w => w.Id == id) ?? _rows.FirstOrDefault();
        Count.Text = UiText.Format("Simulator.WeightIdCountFormat", _filtered.Count);
        Preview();
    }
    private void BuildRatioFilters()
    {
        if (_data == null) return;
        var ratios = _data.Weights.GroupBy(w => w.RatioKey).Select(g => g.First())
            .Where(w => w.RatioParts.Length > 0)
            .OrderBy(w => w.RatioParts.Length).ThenBy(w => w.RatioParts.FirstOrDefault()).ToList();
        var firstRowCount = (ratios.Count + 1) / 2;
        foreach (var row in ratios)
        {
            var parts = row.RatioParts;
            if (parts.Length == 0) continue;
            var total = parts.Sum();
            var percentages = string.Join(" / ", parts.Select(v => $"{v * 100d / total:0.##}%"));
            var content = new StackPanel();
            content.Children.Add(CreatePie(parts));
            content.Children.Add(new TextBlock { Text = row.RatioKey, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) });
            var button = new ToggleButton
            {
                Content = content, Tag = row.RatioKey, Style = (Style)FindResource("RatioFilter"),
                ToolTip = UiText.Format("Simulator.RatioFilterHintFormat", percentages)
            };
            System.Windows.Automation.AutomationProperties.SetName(button, UiText.Format("Simulator.RatioAccessibleNameFormat", percentages));
            button.Checked += Ratio_Changed; button.Unchecked += Ratio_Changed;
            _ratioFilters.Add(button);
            (_ratioFilters.Count <= firstRowCount ? FirstRatioRow : SecondRatioRow).Children.Add(button);
        }
    }
    private Canvas CreatePie(int[] parts)
    {
        const double size = 24, radius = 11, center = size / 2;
        var canvas = new Canvas { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center };
        var total = parts.Sum();
        var angle = -Math.PI / 2;
        for (var i = 0; i < parts.Length; i++)
        {
            var brushKey = $"Theme.Ratio.Slice{i + 1}";
            if (parts.Length == 1)
            {
                var circle = new Ellipse { Width = radius * 2, Height = radius * 2 };
                circle.SetResourceReference(Shape.FillProperty, brushKey);
                Canvas.SetLeft(circle, 1); Canvas.SetTop(circle, 1); canvas.Children.Add(circle);
                break;
            }
            var sweep = parts[i] * 2 * Math.PI / total;
            var start = new Point(center + radius * Math.Cos(angle), center + radius * Math.Sin(angle));
            var end = new Point(center + radius * Math.Cos(angle + sweep), center + radius * Math.Sin(angle + sweep));
            var figure = new PathFigure { StartPoint = new Point(center, center), IsClosed = true };
            figure.Segments.Add(new LineSegment(start, true));
            figure.Segments.Add(new ArcSegment(end, new Size(radius, radius), 0, sweep > Math.PI, SweepDirection.Clockwise, true));
            var slice = new System.Windows.Shapes.Path { Data = new PathGeometry([figure]), StrokeThickness = 0.6 };
            slice.SetResourceReference(Shape.FillProperty, brushKey);
            slice.SetResourceReference(Shape.StrokeProperty, "Theme.PanelBackground");
            canvas.Children.Add(slice);
            angle += sweep;
        }
        return canvas;
    }
    private void Ratio_Changed(object sender, RoutedEventArgs e) { if (!_clearingRatios) Filter(); }
    private void ClearRatios_Click(object sender, RoutedEventArgs e)
    {
        _clearingRatios = true;
        foreach (var button in _ratioFilters) button.IsChecked = false;
        _clearingRatios = false;
        Filter();
    }
    private void More() { foreach (var row in _filtered.Skip(_rows.Count).Take(500)) _rows.Add(row); }
    private void Scrolled(object sender, ScrollChangedEventArgs e)
    { if (e.VerticalChange > 0 && e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 10) More(); }
    private void Selection_Changed(object sender, SelectionChangedEventArgs e) => Preview();
    private void Level_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => Preview();
    private void Formula_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_settingFormula && _data != null) Preview();
    }
    private void SetFormulaFields()
    {
        if (_data == null) return;
        _settingFormula = true;
        ItemConstant.Text = _data.Item.ToString(System.Globalization.CultureInfo.InvariantCulture);
        WearableConstant.Text = _data.Wearable.ToString(System.Globalization.CultureInfo.InvariantCulture);
        HoldableConstant.Text = _data.Holdable.ToString(System.Globalization.CultureInfo.InvariantCulture);
        ValueConstant.Text = _data.Exponent.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _settingFormula = false;
        FormulaMessage.Text = UiText.Get("Simulator.UsingDatabaseFormulaStatus");
    }
    private bool TryFormula(out AttributeWeightsData formula)
    {
        formula = _data!;
        var fields = new[] { ItemConstant, WearableConstant, HoldableConstant, ValueConstant };
        var values = new int[4];
        for (var i = 0; i < fields.Length; i++)
        {
            if (!int.TryParse(fields[i].Text, out values[i]) || values[i] < 0 || (i == 3 && values[i] == 0))
            {
                FormulaMessage.Text = UiText.Get("Simulator.InvalidFormulaConstantsStatus");
                return false;
            }
        }
        formula = _data! with { Item = values[0], Wearable = values[1], Holdable = values[2], Exponent = values[3] };
        FormulaMessage.Text = formula.Item == _data!.Item && formula.Wearable == _data.Wearable && formula.Holdable == _data.Holdable && formula.Exponent == _data.Exponent
            ? UiText.Get("Simulator.UsingDatabaseFormulaStatus") : UiText.Get("Simulator.TemporaryFormulaOverridesStatus");
        return true;
    }
    private async void ResetFormula_Click(object sender, RoutedEventArgs e)
    {
        if (_data == null) return;
        FormulaSettings.IsEnabled = false;
        try
        {
            var current = await Task.Run(_source.Load);
            _data = _data with { Item = current.Item, Wearable = current.Wearable, Holdable = current.Holdable, Exponent = current.Exponent };
            SetFormulaFields();
            Preview();
        }
        catch (Exception ex) { FormulaMessage.Text = UiText.Format("Simulator.ResetFormulaFailedFormat", ex.Message); }
        finally { FormulaSettings.IsEnabled = true; }
    }
    private void Preview()
    {
        if (Stats == null) return;
        Stats.ItemsSource = null;
        if (_data == null || Slots.SelectedItem is not AttributeSlot slot || Grade.SelectedItem is not AttributeGrade grade || Weights.SelectedItem is not AttributeWeight weights) { Title.Text = UiText.Get("Simulator.SelectWeightIdHeading"); return; }
        Title.Text = UiText.Format("Simulator.SelectedWeightHeadingFormat", weights.Id);
        if (!TryFormula(out var formula)) return;
        int[] values;
        try { values = AttributeWeightsService.Calculate(formula, slot, grade, weights, (int)Level.Value); }
        catch (ArgumentOutOfRangeException) { FormulaMessage.Text = UiText.Get("Simulator.FormulaResultsOutsideRange"); return; }
        Stats.ItemsSource = new[] { "Strength", "Dexterity", "Stamina", "Intelligence", "Spirit" }.Select((name, i) => new { Name = UiText.Get($"Simulator.{name}Attribute"), Value = values[i], Percent = weights.Percentage(i), Brush = TryFindResource($"Theme.Attribute.{name}") });
    }
}
