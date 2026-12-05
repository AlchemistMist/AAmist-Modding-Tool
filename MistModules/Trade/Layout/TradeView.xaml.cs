// Author: AAmistAI
using MistCore.Localisation;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using MistModules.Contracts;
using MistModules.Trade.Services;

namespace MistModules.Trade.Layout;

public partial class TradeView : UserControl, IDataWindowSessionContent
{
    private readonly TradeService _service;
    private readonly CargoRulesService _cargo;
    private readonly TradeMode _mode;
    private readonly Func<string?, BitmapSource?>? _iconFactory;
    private readonly Action<string, long>? _navigate;
    private readonly Dictionary<string, BitmapSource?> _icons = [];
    private readonly ObservableCollection<DisplayRow> _results = [];
    private readonly ObservableCollection<MaterialDraft> _materials = [];
    private TradeDetail? _detail;
    private CargoRules? _original;
    private DisplayRow? _selected;
    private State? _restore;
    private bool _busy, _more, _loadingMore, _setting, _started;
    private long _total;
    private string _query = "";
    public bool IsBusy => _busy || _loadingMore;

    public TradeView(TradeService service, CargoRulesService cargo, TradeMode mode, Func<string?, BitmapSource?>? iconFactory = null,
        Action<string, long>? navigate = null)
    {
        _service = service; _cargo = cargo; _mode = mode; _iconFactory = iconFactory; _navigate = navigate;
        InitializeComponent(); Results.ItemsSource = _results; Materials.ItemsSource = _materials;
        SearchTitle.Text = mode switch { TradeMode.TurnIns => UiText.Get("Trade.TurnInBrowserModeLabel"), TradeMode.Cargo => UiText.Get("Trade.CargoModeLabel"), TradeMode.Prices => UiText.Get("Trade.PackPricesModeLabel"), _ => UiText.Get("Trade.PackBrowserModeLabel") };
        RecipesTab.Visibility = mode == TradeMode.TurnIns ? Visibility.Collapsed : Visibility.Visible;
        SupplyTab.Visibility = mode is TradeMode.Cargo or TradeMode.TurnIns ? Visibility.Visible : Visibility.Collapsed;
        SupplyTab.Header = mode == TradeMode.Cargo ? UiText.Get("Trade.SupplyPacksByTagTab") : UiText.Get("Trade.AcceptedPacksTab");
        PricesTab.Visibility = mode is TradeMode.Prices or TradeMode.Cargo ? Visibility.Visible : Visibility.Collapsed;
        RulesTab.Visibility = CargoPricePanel.Visibility = mode == TradeMode.Cargo ? Visibility.Visible : Visibility.Collapsed;
        Tabs.SelectedItem = mode switch { TradeMode.Prices or TradeMode.Cargo => PricesTab, TradeMode.TurnIns => SupplyTab, _ => RecipesTab };
        Results.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(Results_ScrollChanged));
        Loaded += OnLoaded;
        Update();
    }

    private BitmapSource? Icon(string? filename)
    {
        if (string.IsNullOrEmpty(filename) || _iconFactory is null) return null;
        if (!_icons.TryGetValue(filename, out var icon))
        {
            if (_icons.Count > 2000) _icons.Clear();
            _icons[filename] = icon = _iconFactory(filename);
        }
        return icon;
    }
    private DisplayRow Display(TradeRow row) => new(row, Icon(row.IconFilename));
    public sealed record DisplayRow(TradeRow Row, BitmapSource? Icon)
    {
        public long Id => Row.Id;
        public string Name => Row.Name;
        public string Context => Row.Context;
        public string Info => Row.Info;
    }
    private void Update()
    {
        if (SearchButton is null) return;
        SearchButton.IsEnabled = SearchText.IsEnabled = Results.IsEnabled = Tabs.IsEnabled = !_busy;
        SaveRules.IsEnabled = !_busy && _original is not null;
        Count.Text = UiText.Format("Trade.SearchResultsCountFormat", _results.Count, _total) + (_loadingMore ? UiText.Get("Trade.LoadingMoreResultsSuffix") : "");
    }
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_started) return; _started = true;
        var state = _restore; _restore = null;
        if (state is not null) SearchText.Text = state.Query;
        await SearchAsync();
        if (state?.Selected is not { } id) return;
        try
        {
            var row = _results.FirstOrDefault(r => r.Id == id);
            if (row is null)
            {
                var page = await Task.Run(() => _service.Search(_mode, id.ToString(CultureInfo.InvariantCulture)));
                row = page.Rows.Where(r => r.Id == id).Select(Display).FirstOrDefault();
            }
            if (row is null) { Status.Text = UiText.Get("Trade.SavedSelectionMissing"); return; }
            await LoadAsync(row, state);
            _setting = true; Results.SelectedItem = _results.FirstOrDefault(r => r.Id == id); _setting = false;
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }
    private async void Search_Click(object sender, RoutedEventArgs e) => await SearchAsync();
    private async void Search_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; await SearchAsync(); } }
    private async Task SearchAsync()
    {
        if (IsBusy || !CanLeave()) return;
        _busy = true; Update();
        try
        {
            _query = SearchText.Text;
            var page = await Task.Run(() => _service.Search(_mode, _query));
            _setting = true; _results.Clear(); foreach (var row in page.Rows) _results.Add(Display(row)); _setting = false;
            _total = page.Total; _more = page.Rows.Count == TradeService.BatchSize && _results.Count < _total;
            _selected = null; _detail = null; _original = null;
            Recipes.ItemsSource = Buyers.ItemsSource = Supply.ItemsSource = Destination.ItemsSource = PriceCells.ItemsSource = null;
            _materials.Clear(); Title.Text = UiText.Get("Trade.SelectResultHint"); Summary.Text = ""; Payout.Text = CargoPrice.Text = Production.Text = "";
            SelectedIcon.Source = null; Status.Text = "";
        }
        catch (Exception ex) { _more = false; Status.Text = ex.Message; }
        finally { _setting = false; _busy = false; Update(); }
    }
    private async void Results_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (!_more || IsBusy || e.OriginalSource is not ScrollViewer scroll || scroll.ScrollableHeight - scroll.VerticalOffset > 160) return;
        _loadingMore = true; Update();
        try
        {
            var page = await Task.Run(() => _service.Search(_mode, _query, _results[^1].Id, false));
            foreach (var row in page.Rows) _results.Add(Display(row));
            _more = page.Rows.Count == TradeService.BatchSize && _results.Count < _total;
        }
        catch (Exception ex) { _more = false; Status.Text = ex.Message; }
        finally { _loadingMore = false; Update(); }
    }
    private async void Result_Selected(object sender, SelectionChangedEventArgs e)
    {
        if (_setting || IsBusy || Results.SelectedItem is not DisplayRow row) return;
        if (!CanLeave())
        { _setting = true; Results.SelectedItem = _selected; _setting = false; return; }
        await LoadAsync(row);
    }
    private async Task LoadAsync(DisplayRow row, State? state = null)
    {
        _busy = true; Update();
        try
        {
            var loaded = await Task.Run(() => (_service.Load(_mode, row.Row), _mode == TradeMode.Cargo ? _cargo.Load(row.Id) : null));
            _setting = true; _detail = loaded.Item1; _original = loaded.Item2; _selected = row;
            Title.Text = row.Name; SelectedIcon.Source = row.Icon; Summary.Text = _detail.Summary;
            Recipes.ItemsSource = _detail.Recipes.Select(Display).ToList(); Buyers.ItemsSource = _detail.Buyers;
            Supply.ItemsSource = _detail.Supply.Select(Display).ToList(); Destination.ItemsSource = _detail.Buyers;
            Destination.SelectedItem = _detail.Buyers.FirstOrDefault(b => b.Enabled) ?? _detail.Buyers.FirstOrDefault();
            Demand.Text = _detail.Settings.Demand.ToString(CultureInfo.InvariantCulture);
            Interest.Text = _detail.Settings.Interest.ToString(CultureInfo.InvariantCulture);
            Age.Text = Stock.Text = "0"; EventMultiplier.Text = "1"; Split.IsChecked = false;
            _materials.Clear();
            if (_original is { } rules)
            {
                OutputCount.Text = rules.Count.ToString(CultureInfo.InvariantCulture); CargoRatio.Text = rules.Ratio.ToString(CultureInfo.InvariantCulture);
                CargoProfit.Text = rules.Profit.ToString(CultureInfo.InvariantCulture);
                foreach (var m in rules.Materials) AddMaterial(new(m.Id, m.TagId.ToString(CultureInfo.InvariantCulture), m.Count.ToString(CultureInfo.InvariantCulture), "0"));
            }
            if (state is not null)
            {
                Demand.Text = state.Demand; Age.Text = state.Age; Stock.Text = state.Stock;
                EventMultiplier.Text = state.Event; Interest.Text = state.Interest; Split.IsChecked = state.Split;
                Destination.SelectedItem = _detail.Buyers.FirstOrDefault(b => b.Id == state.Buyer) ?? Destination.SelectedItem;
                if (state.Original is not null)
                {
                    // Preserve the original snapshot so saving a restored draft still detects conflicts.
                    _original = state.Original; OutputCount.Text = state.Output; CargoRatio.Text = state.Ratio; CargoProfit.Text = state.Profit;
                    _materials.Clear(); foreach (var m in state.Materials) AddMaterial(new(m.Id, m.Tag, m.Required, m.Available));
                }
                else foreach (var material in _materials)
                    material.Available = state.Materials.FirstOrDefault(m => m.Id == material.Id)?.Available ?? "0";
                if (state.Tab >= 0 && state.Tab < Tabs.Items.Count && ((TabItem)Tabs.Items[state.Tab]).Visibility == Visibility.Visible) Tabs.SelectedIndex = state.Tab;
            }
            Status.Text = "";
        }
        catch (Exception ex)
        {
            _detail = null; _original = null; Status.Text = ex.Message;
            Payout.Text = CargoPrice.Text = UiText.Get("Trade.PriceDataUnavailable");
        }
        finally { _setting = false; _busy = false; Update(); Calculate(); }
    }
    private static long Whole(string value, string field) => long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
        ? number : throw new ArgumentException(UiText.Format("Trade.WholeNumberRequiredFormat", field));
    private static double Number(string value, string field) => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)
        ? number : throw new ArgumentException(UiText.Format("Trade.FiniteNumberRequiredFormat", field));
    private void Input_Changed(object sender, RoutedEventArgs e) { if (!_setting) Calculate(); }
    private void Rule_Changed(object sender, TextChangedEventArgs e) { if (!_setting) Calculate(); }
    private void Material_EditEnding(object sender, DataGridCellEditEndingEventArgs e) => Dispatcher.BeginInvoke(new Action(Calculate));
    private void Calculate()
    {
        if (_detail is null || _setting || _mode == TradeMode.TurnIns) return;
        try
        {
            var demand = checked((int)Whole(Demand.Text, UiText.Get("Trade.DemandInputName")));
            var age = Whole(Age.Text, UiText.Get("Trade.AgeInputName")); if (age < 0) throw new ArgumentException(UiText.Get("Trade.PackAgeCannotBeNegative"));
            var multiplier = checked((float)Number(EventMultiplier.Text, UiText.Get("Trade.EventMultiplierLabel")));
            var interest = Number(Interest.Text, UiText.Get("Trade.InterestInputName"));
            var fresh = _detail.Freshness.FirstOrDefault(f => age <= f.Seconds) ?? _detail.Freshness.LastOrDefault();
            var share = fresh?.SellerShare is > 0 ? fresh.SellerShare.Value : _detail.Settings.SellerShare;
            if (Destination.SelectedItem is TradeBuyer buyer)
            {
                var payout = TradePricing.Pack(buyer.Refund, buyer.Profit, buyer.Ratio, demand, fresh?.Rate ?? 1000, multiplier, interest, share, false);
                string Reward(long amount) => buyer.CurrencyId == 0 ? TradePricing.Money(amount) : UiText.Format("Trade.PayoutItemsFormat", amount, buyer.Currency, buyer.CurrencyId);
                var total = buyer.CurrencyId == 0 ? payout.Total : TradePricing.Coins(payout.Total, _detail.Settings.CoinUnits);
                var seller = Split.IsChecked == true ? TradePricing.Round(total * share / 10m) : total;
                Payout.Text = UiText.Format("Trade.PayoutBreakdownFormat", TradePricing.Money(payout.Base), (fresh?.Rate ?? 1000) / 10d, share * 10,
                    Reward(buyer.CurrencyId == 0 ? payout.BeforeInterest : TradePricing.Coins(payout.BeforeInterest, _detail.Settings.CoinUnits)),
                    Reward(total), Reward(seller), Reward(total - seller))
                    + (!buyer.Enabled ? Environment.NewLine + UiText.Get("Trade.NpcNotSpecialtyBuyerNotice") : "")
                    + (buyer.ZoneId == 0 ? Environment.NewLine + UiText.Get("Trade.DestinationSpawnRequiredNotice") : "");
            }
            else Payout.Text = UiText.Get("Trade.NoAcceptanceBundle");
            if (_mode != TradeMode.Cargo) return;
            var stock = checked((uint)Whole(Stock.Text, UiText.Get("Trade.CargoStockInputName")));
            var draft = Draft();
            var index = TradePricing.SelectIndex(_detail.Indices, stock);
            var price = TradePricing.Cargo(_detail.Refund, draft.Profit, draft.Ratio, index, multiplier);
            CargoPrice.Text = UiText.Format("Trade.CargoStockAndPriceFormat", index.Label, TradePricing.Money(checked((long)price)), stock, _detail.Settings.StockLimit)
                + (stock == 0 ? " " + UiText.Get("Trade.NoCargoToBuyNotice") : "") + (Dirty ? " " + UiText.Get("Trade.UnsavedCargoValuesNotice") : "");
            PriceCells.ItemsSource = _detail.Indices.Select(i => new PriceCell(i.Stock < 0 ? UiText.Get("Trade.FallbackStockLabel") : $"≤ {i.Stock}", i.Label, i.PriceIndex, i.Charge,
                TradePricing.Money(checked((long)TradePricing.Cargo(_detail.Refund, draft.Profit, draft.Ratio, i, multiplier))))).ToList();
            var produced = CargoRulesService.Produced(stock, _detail.Settings.StockLimit, draft.Count,
                _materials.Select(m => (Whole(m.Available, UiText.Get("Trade.AvailableSupplyInputName")), Whole(m.Required, UiText.Get("Trade.RequiredPackCountLabel")))));
            Production.Text = UiText.Format("Trade.CargoProductionForecastFormat", produced, produced / draft.Count, stock + produced);
        }
        catch (Exception ex)
        {
            Payout.Text = ex.Message;
            if (_mode == TradeMode.Cargo) { CargoPrice.Text = Production.Text = ex.Message; PriceCells.ItemsSource = null; }
        }
    }
    private sealed record PriceCell(string Stock, string Label, long PriceIndex, long Charge, string Price);
    private CargoRules Draft()
    {
        if (_original is null) throw new InvalidOperationException(UiText.Get("Trade.SelectCargoDefinitionHint"));
        return new(_original.Id, _original.CategoryId, Whole(OutputCount.Text, UiText.Get("Trade.CargoSupplyBatchCount")), Whole(CargoProfit.Text, UiText.Get("Trade.ProfitInputName")), Whole(CargoRatio.Text, UiText.Get("Trade.PriceRatioInputName")),
            _materials.Select(m => new CargoMaterial(m.Id, Whole(m.Tag, UiText.Get("Trade.SupplyTagLabel")), Whole(m.Required, UiText.Get("Trade.RequiredPackCountLabel")))).ToList());
    }
    private bool Dirty
    {
        get
        {
            if (_original is null) return false;
            try { var d = Draft(); return d.Count != _original.Count || d.Profit != _original.Profit || d.Ratio != _original.Ratio || !d.Materials.SequenceEqual(_original.Materials); }
            catch { return true; }
        }
    }
    private bool CanLeave() => !Dirty || MessageBox.Show(UiText.Get("Trade.DiscardCargoRulesPrompt"), UiText.Get("Trade.CargoRulesDialogTitle"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    public bool CanClose() => !IsBusy && CanLeave();
    private void AddMaterial(MaterialDraft material) { material.PropertyChanged += (_, _) => Calculate(); _materials.Add(material); }
    private void AddSupply_Click(object sender, RoutedEventArgs e)
    {
        if (_original is null) return;
        AddMaterial(new(_materials.Select(m => m.Id).Append(0).Min() - 1, "0", "1", "0")); Calculate();
    }
    private void RemoveSupply_Click(object sender, RoutedEventArgs e)
    { if (Materials.SelectedItem is MaterialDraft row) { _materials.Remove(row); Calculate(); } }
    private async void SaveRules_Click(object sender, RoutedEventArgs e)
    {
        if (_original is null || IsBusy) return;
        Materials.CommitEdit(DataGridEditingUnit.Cell, true); Materials.CommitEdit(DataGridEditingUnit.Row, true);
        _busy = true; Update();
        try
        {
            var state = JsonSerializer.Deserialize<State>(CaptureState())! with { Original = null };
            var draft = Draft(); var original = _original;
            _original = await Task.Run(() => _cargo.Save(original, draft));
            if (_selected is { } row)
            {
                var page = await Task.Run(() => _service.Search(_mode, row.Id.ToString(CultureInfo.InvariantCulture)));
                var refreshed = Display(page.Rows.Single(r => r.Id == row.Id));
                _setting = true;
                var index = _results.IndexOf(row); if (index >= 0) _results[index] = refreshed;
                Results.SelectedItem = index >= 0 ? refreshed : null;
                _setting = false;
                await LoadAsync(refreshed, state);
            }
            Status.Text = UiText.Get("Trade.CargoRulesSavedStatus");
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { _setting = false; _busy = false; Update(); Calculate(); }
    }
    private async void Reload_Click(object sender, RoutedEventArgs e) { if (!IsBusy && _selected is { } row && CanLeave()) await LoadAsync(row); }
    private void OpenItem_Click(object sender, RoutedEventArgs e) { if (_selected?.Row.ItemId is > 0) _navigate?.Invoke("items", _selected.Row.ItemId); }
    private void OpenRecipe_Click(object sender, RoutedEventArgs e) { if (Recipes.SelectedItem is DisplayRow r && r.Row.CraftId > 0) _navigate?.Invoke("crafts", r.Row.CraftId); }
    private void OpenIngredient_Click(object sender, RoutedEventArgs e) { if (Recipes.SelectedItem is DisplayRow r && r.Row.ItemId > 0) _navigate?.Invoke("items", r.Row.ItemId); }
    private void OpenSupply_Click(object sender, RoutedEventArgs e) { if (Supply.SelectedItem is DisplayRow r && r.Row.ItemId > 0) _navigate?.Invoke("items", r.Row.ItemId); }
    private void OpenNpc_Click(object sender, RoutedEventArgs e) { if (Buyers.SelectedItem is TradeBuyer r) _navigate?.Invoke("npcs", r.NpcId); }
    public sealed class MaterialDraft(long id, string tag, string required, string available) : INotifyPropertyChanged
    {
        public long Id { get; } = id;
        private string _tag = tag, _required = required, _available = available;
        public string Tag { get => _tag; set { _tag = value; PropertyChanged?.Invoke(this, new(nameof(Tag))); } }
        public string Required { get => _required; set { _required = value; PropertyChanged?.Invoke(this, new(nameof(Required))); } }
        public string Available { get => _available; set { _available = value; PropertyChanged?.Invoke(this, new(nameof(Available))); } }
        public event PropertyChangedEventHandler? PropertyChanged;
    }
    public sealed record MaterialState(long Id, string Tag, string Required, string Available);
    public sealed record State(string Query, long? Selected, long? Buyer, int Tab, string Demand, string Age, string Event,
        string Interest, string Stock, bool Split, CargoRules? Original, string Output, string Ratio, string Profit, List<MaterialState> Materials);
    public string CaptureState() => JsonSerializer.Serialize(new State(SearchText.Text, _selected?.Id, (Destination.SelectedItem as TradeBuyer)?.Id,
        Tabs.SelectedIndex, Demand.Text, Age.Text, EventMultiplier.Text, Interest.Text, Stock.Text, Split.IsChecked == true,
        Dirty ? _original : null, OutputCount.Text, CargoRatio.Text, CargoProfit.Text,
        _materials.Select(m => new MaterialState(m.Id, m.Tag, m.Required, m.Available)).ToList()));
    public void RestoreState(string state)
    {
        try
        {
            _restore = JsonSerializer.Deserialize<State>(state);
            if (IsLoaded && !IsBusy) { _started = false; OnLoaded(this, new RoutedEventArgs()); }
        }
        catch (JsonException) { Status.Text = UiText.Get("Trade.SavedWorkspaceUnreadable"); }
    }
}
