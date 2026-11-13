// Author: AAmistAI
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using MistModules.Contracts;
using MistModules.Loot.Services;

namespace MistModules.Loot.Layout;

public sealed class LootSheetsView : UserControl, IDataWindowSessionContent
{
    private readonly LootSheetStore _store;
    private readonly LootService _service;
    private readonly LootView _editor;
    private readonly ComboBox _sheets = new() { Width = 240, DisplayMemberPath = "Name", SelectedValuePath = "Id", Margin = new Thickness(6) };
    private readonly TextBox _name = new() { Width = 200, Margin = new Thickness(6), ToolTip = "Sheet name for Create or Rename" };
    private readonly StackPanel _packs = new();
    private readonly TextBlock _status = new() { Margin = new Thickness(6), TextWrapping = TextWrapping.Wrap };
    private readonly TabControl _tabs = new();
    private readonly TabItem _overview;
    private readonly TabItem _packTab;
    private int _version;
    private bool _loading;
    private long? SheetId => _sheets.SelectedValue is long id ? id : null;

    public LootSheetsView(LootSheetStore store, LootService service, LootView editor)
    {
        _store = store; _service = service; _editor = editor;
        var root = new DockPanel { Margin = new Thickness(8) }; Content = root;
        var bar = new WrapPanel(); DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);
        bar.Children.Add(new TextBlock { Text = "Loot Sheets", VerticalAlignment = VerticalAlignment.Center });
        bar.Children.Add(_sheets); bar.Children.Add(_name);
        Button(bar, "Create", () => ReloadSheets(_store.Create(_name.Text)));
        Button(bar, "Rename", () => { if (SheetId is { } id) { _store.Rename(id, _name.Text); ReloadSheets(id); } });
        Button(bar, "Delete sheet", () =>
        {
            if (SheetId is not { } id) return;
            if (MessageBox.Show(Window.GetWindow(this), "Delete this sheet? Its loot packs will not be deleted.", "Delete loot sheet", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            _store.Delete(id); ReloadSheets();
        });
        Button(bar, "Add current pack to sheet", () =>
        {
            if (SheetId is not { } id) throw new InvalidOperationException("Create or select a sheet first.");
            if (_editor.IsBusy) throw new InvalidOperationException("Wait for the pack editor to finish loading.");
            if (_editor.CurrentPackId is not { } pack) throw new InvalidOperationException("Open or create and apply a pack in the Pack editor tab first.");
            _store.Add(id, pack); _ = RefreshAsync();
        });
        Button(bar, "Refresh", () => { var id = SheetId; ReloadSheets(id); });
        DockPanel.SetDock(_status, Dock.Bottom); root.Children.Add(_status); root.Children.Add(_tabs);
        _overview = new TabItem { Header = "Sheet overview", Content = new ScrollViewer { Content = _packs, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
        _packTab = new TabItem { Header = "Pack editor", Content = editor };
        _tabs.Items.Add(_overview); _tabs.Items.Add(_packTab);
        _sheets.SelectionChanged += (_, _) => { if (_sheets.SelectedItem is LootSheet sheet) _name.Text = sheet.Name; _ = RefreshAsync(); };
        _tabs.SelectionChanged += (_, e) => { if (e.Source == _tabs && _tabs.SelectedItem == _overview) _ = RefreshAsync(); };
        _editor.PackApplied += () => { if (_tabs.SelectedItem == _overview) _ = RefreshAsync(); };
        ReloadSheets();
    }
    private void Button(Panel panel, string title, Action action)
    {
        var b = new Button { Content = title, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(3) };
        b.Click += (_, _) => { try { action(); } catch (Exception ex) { _status.Text = ex.Message; } }; panel.Children.Add(b);
    }
    private void ReloadSheets(long? selected = null)
    {
        var sheets = _store.List(); _sheets.ItemsSource = sheets;
        _sheets.SelectedItem = sheets.FirstOrDefault(s => s.Id == selected) ?? sheets.FirstOrDefault();
        if (sheets.Count == 0) _ = RefreshAsync();
    }
    private async Task RefreshAsync()
    {
        var version = ++_version; var sheet = SheetId;
        _packs.Children.Clear();
        if (sheet is null) { _loading = false; _status.Text = "Create a sheet, then add saved packs from the Pack editor tab. Sheets only organise packs; they do not combine reward rolls."; return; }
        _loading = true; _status.Text = "Loading sheet...";
        try
        {
            var previews = await Task.Run(() => _store.Packs(sheet.Value).Select(id =>
            {
                try
                {
                    var detail = _service.Load(false, id);
                    var info = _service.ItemInfo(detail.Records.Where(r => r.Table == "loots").Select(r => LootService.Number(r, "item_id")));
                    return (Id: id, Title: detail.Title, Rows: LootRates.Preview(detail, detail.Records, info), Error: (string?)null);
                }
                catch (Exception ex) { return (Id: id, Title: "Unavailable pack", Rows: new List<LootPreview>(), Error: ex.Message); }
            }).ToList());
            if (version != _version) return;
            foreach (var pack in previews)
            {
                var body = new StackPanel(); var actions = new WrapPanel(); body.Children.Add(actions);
                Button(actions, "Open / edit pack", () => { if (_editor.OpenPack(pack.Id)) _tabs.SelectedItem = _packTab; });
                Button(actions, "Remove from sheet", () => { _store.Remove(sheet.Value, pack.Id); _ = RefreshAsync(); });
                if (pack.Error is not null) body.Children.Add(new TextBlock { Text = pack.Error, TextWrapping = TextWrapping.Wrap });
                else
                {
                    var grid = new DataGrid { ItemsSource = pack.Rows, AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, CanUserDeleteRows = false, MaxHeight = 400, Margin = new Thickness(4) };
                    foreach (var (header, path) in new[] { ("Item ID", "ItemId"), ("Item", "Name"), ("Amount", "Amount"), ("Chance", "Chance"), ("Group", "Group"), ("Notes", "Notes") })
                        grid.Columns.Add(new DataGridTextColumn { Header = header, Binding = new Binding(path), Width = path == "Name" ? new DataGridLength(1, DataGridLengthUnitType.Star) : DataGridLength.Auto });
                    body.Children.Add(grid);
                }
                _packs.Children.Add(new Expander { Header = $"#{pack.Id} - {pack.Title} ({pack.Rows.Count} entries)", IsExpanded = true, Content = body, Margin = new Thickness(0, 4, 0, 8) });
            }
            _status.Text = $"{previews.Count} packs. Sheet links save automatically. Pack edits use Apply in the Pack editor and affect every sheet and consumer of that pack.";
        }
        catch (Exception ex) { if (version == _version) _status.Text = ex.Message; }
        finally { if (version == _version) _loading = false; }
    }
    public bool IsBusy => _loading || _editor.IsBusy;
    public bool CanClose() => _editor.CanClose();
    public string CaptureState() => JsonSerializer.Serialize(new Saved(SheetId, _tabs.SelectedIndex, _editor.CaptureState()));
    public void RestoreState(string state)
    {
        if (JsonSerializer.Deserialize<Saved>(state) is not { } saved) return;
        _editor.RestoreState(saved.Editor); ReloadSheets(saved.Sheet); _tabs.SelectedIndex = Math.Clamp(saved.Tab, 0, 1);
    }
    public sealed record Saved(long? Sheet, int Tab, string Editor);
}
