// Author: AAmistAI
using MistCore.Localisation;
using System.Data;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using MistCore.Data.Imaging;
using MistModules.Contracts;
using MistModules.Items.Services;

namespace MistModules.Items.Layout;

public sealed class AhBotView : UserControl, IDataWindowSessionContent
{
    private readonly AhBotService _service;
    private readonly ItemService _items;
    private readonly IconLoader _icons;
    private readonly ItemsView _search;
    private readonly ComboBox _files = new() { MinWidth = 240, Margin = new Thickness(4) };
    private readonly DataGrid _sheet = new() { AutoGenerateColumns = false, SelectionUnit = DataGridSelectionUnit.Cell, IsReadOnly = true, CanUserAddRows = false, CanUserDeleteRows = false };
    private readonly TextBlock _status = new() { Margin = new Thickness(8), TextWrapping = TextWrapping.Wrap };
    private readonly TextBox _name = new() { Width = 160, Margin = new Thickness(4), ToolTip = UiText.Get("Items.AhBotCsvFilenameTooltip") };
    private readonly Button _edit = new() { Content = UiText.Get("Common.Edit") }, _apply = new() { Content = UiText.Get("Common.Apply") }, _discard = new() { Content = UiText.Get("Common.Discard") }, _insert = new() { Content = UiText.Get("Items.AhBotAddItemToSelectedCellAction") };
    private DataTable? _table;
    private string? _current;
    private string _original = "";
    private bool _changing;
    public AhBotView(AhBotService service, ItemService items, IconLoader icons)
    {
        _service = service; _items = items; _icons = icons;
        _search = new ItemsView(items, icons, listColumns: ["Icon", "Id", "Name"], detailsVisible: false);
        var root = new Grid(); root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(420) }); root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) }); root.ColumnDefinitions.Add(new ColumnDefinition());
        var left = new DockPanel(); DockPanel.SetDock(_insert, Dock.Bottom); left.Children.Add(_insert); left.Children.Add(_search); root.Children.Add(left);
        var splitter = new GridSplitter { Width = 8, HorizontalAlignment = HorizontalAlignment.Stretch }; Grid.SetColumn(splitter, 1); root.Children.Add(splitter);
        var right = new DockPanel(); Grid.SetColumn(right, 2); root.Children.Add(right);
        var bar = new WrapPanel(); DockPanel.SetDock(bar, Dock.Top); right.Children.Add(bar);
        bar.Children.Add(_files); bar.Children.Add(_name);
        Button Add(string label, Action action) { var b = new Button { Content = label, Margin = new Thickness(4), Padding = new Thickness(8, 4, 8, 4) }; b.Click += (_, _) => Run(action); bar.Children.Add(b); return b; }
        Add(UiText.Get("Items.AhBotCreateCsvAction"), () => { if (!Leave()) return; var name = _name.Text.Trim(); if (!name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) name += ".csv"; _service.Create(name); Refresh(name); });
        Add(UiText.Get("Common.View"), () => { if (Leave()) Load(_current); });
        foreach (var b in new[] { _edit, _apply, _discard }) { b.Margin = new Thickness(4); b.Padding = new Thickness(8, 4, 8, 4); bar.Children.Add(b); }
        DockPanel.SetDock(_status, Dock.Bottom); right.Children.Add(_status); right.Children.Add(_sheet); Content = root;
        _files.SelectionChanged += (_, _) => Run(() => { if (_changing) return; var next = _files.SelectedItem as string; if (!Leave()) { _changing = true; _files.SelectedItem = _current; _changing = false; return; } Load(next); });
        _edit.Click += (_, _) => { _sheet.IsReadOnly = false; Update(); };
        _apply.Click += (_, _) => Run(Save);
        _discard.Click += (_, _) => Run(() => { if (Leave()) Load(_current); });
        _insert.Click += async (_, _) =>
        {
            try
            {
                if (_sheet.IsReadOnly || _search.SelectedItemId is not { } id || _sheet.CurrentCell.Item is not DataRowView row || _sheet.CurrentColumn?.SortMemberPath != "ItemTemplateId") { _status.Text = UiText.Get("Items.AhBotSelectItemCellHint"); return; }
                var item = await Task.Run(() => _items.Search(id.ToString(), null, 1).Rows.First(r => r.Id == id));
                row["ItemTemplateId"] = id.ToString(); row["Name"] = item.Name; UpdateIcons();
            }
            catch (Exception ex) { _status.Text = UiText.Format("Items.AhBotInsertItemError", ex.Message); }
        };
        Add(UiText.Get("Items.AhBotAddCsvRowAction"), () => { if (_sheet.IsReadOnly || _table is null) return; var row = _table.Rows.Add(AhBotService.Defaults()); _sheet.ScrollIntoView(_table.DefaultView[_table.Rows.IndexOf(row)]); });
        Add(UiText.Get("Items.AhBotDeleteSelectedCsvRowAction"), () => { if (!_sheet.IsReadOnly && _sheet.CurrentCell.Item is DataRowView row) row.Delete(); });
        _sheet.CellEditEnding += (_, e) =>
        {
            if (e.Column.SortMemberPath == "ItemTemplateId")
                Dispatcher.BeginInvoke(() => Run(UpdateIcons));
        };
        Run(() => Refresh(null));
    }
    private void Run(Action action) { try { action(); } catch (Exception ex) { _status.Text = UiText.Format("Items.AhBotCsvOperationError", ex.Message); } }
    private void Refresh(string? selected) { _changing = true; _files.ItemsSource = _service.Files(); _files.SelectedItem = selected ?? (_files.ItemsSource as string[])?.FirstOrDefault(); _changing = false; Load(_files.SelectedItem as string); }
    private void Load(string? file)
    {
        if (file is null) return;
        var table = _service.Load(file); var original = File.ReadAllText(Path.Combine(_service.DirectoryPath, file));
        _current = file; _table = table; _original = original;
        _sheet.Columns.Clear();
        var factory = new FrameworkElementFactory(typeof(Image)); factory.SetValue(Image.WidthProperty, 28d); factory.SetValue(Image.HeightProperty, 28d); factory.SetBinding(Image.SourceProperty, new Binding("[Icon]"));
        _sheet.Columns.Add(new DataGridTemplateColumn { Header = UiText.Get("Items.AhBotIconColumnHeading"), IsReadOnly = true, CellTemplate = new DataTemplate { VisualTree = factory } });
        foreach (DataColumn column in table.Columns) _sheet.Columns.Add(new DataGridTextColumn { Header = ItemDisplayText.AhBotColumnHeading(column.ColumnName), SortMemberPath = column.ColumnName, Binding = new Binding("[" + column.ColumnName + "]") { UpdateSourceTrigger = UpdateSourceTrigger.LostFocus }, MinWidth = 90 });
        table.Columns.Add("Icon", typeof(System.Windows.Media.ImageSource));
        _sheet.ItemsSource = table.DefaultView; _sheet.IsReadOnly = true;
        UpdateIcons(); table.AcceptChanges(); Update();
        _status.Text = UiText.Format("Items.AhBotOpenedCsvStatus", file, table.Rows.Count, _service.DirectoryPath);
    }
    private void UpdateIcons()
    {
        if (_table is null) return;
        foreach (DataRow row in _table.Rows)
        {
            if (row.RowState == DataRowState.Deleted || !long.TryParse(row["ItemTemplateId"].ToString(), out var id)) continue;
            var filename = _items.GetIconFilename(id);
            row["Icon"] = _icons.Load(filename) is { } image ? DdsBitmap.Create(image) : DBNull.Value;
        }
    }
    private void Update() { _edit.IsEnabled = _table is not null && _sheet.IsReadOnly; _apply.IsEnabled = _discard.IsEnabled = _insert.IsEnabled = _table is not null && !_sheet.IsReadOnly; }
    private void Save()
    {
        _sheet.CommitEdit(DataGridEditingUnit.Cell, true); _sheet.CommitEdit(DataGridEditingUnit.Row, true);
        if (_table is null || _current is null) return;
        var export = _table.Copy(); export.Columns.Remove("Icon");
        _service.Save(_current, export, _original); Load(_current); _status.Text = UiText.Get("Items.AhBotSavedCsvStatus");
    }
    private bool Leave()
    {
        _sheet.CommitEdit(DataGridEditingUnit.Cell, true); _sheet.CommitEdit(DataGridEditingUnit.Row, true);
        if (_table?.GetChanges() is null) return true;
        var choice = MessageBox.Show(UiText.Get("Items.AhBotConfirmApplyCsvChanges"), UiText.Get("Items.AhBotSaveChangesDialogTitle"), MessageBoxButton.YesNoCancel);
        if (choice == MessageBoxResult.Cancel) return false;
        if (choice == MessageBoxResult.Yes) Save();
        return true;
    }
    public bool CanClose() { try { return Leave(); } catch (Exception ex) { _status.Text = UiText.Format("Items.AhBotCloseEditorError", ex.Message); return false; } }
    public sealed record SavedState(string? File, string Original, bool Editing, string[][] Rows);
    public string CaptureState()
    {
        _sheet.CommitEdit(DataGridEditingUnit.Cell, true); _sheet.CommitEdit(DataGridEditingUnit.Row, true);
        return JsonSerializer.Serialize(new SavedState(_current, _original, !_sheet.IsReadOnly,
            _table?.Rows.Cast<DataRow>().Where(r => r.RowState != DataRowState.Deleted).Select(r => AhBotService.Header.Split(',').Select(c => r[c].ToString() ?? "").ToArray()).ToArray() ?? []));
    }
    public void RestoreState(string state)
    {
        var saved = JsonSerializer.Deserialize<SavedState>(state);
        if (saved?.File is null || !_service.Files().Contains(saved.File)) return;
        _files.SelectedItem = saved.File;
        if (!saved.Editing || _table is null) return;
        _table.Rows.Clear();
        foreach (var row in saved.Rows) { var data = _table.NewRow(); for (var i = 0; i < row.Length; i++) data[i] = row[i]; _table.Rows.Add(data); }
        _original = saved.Original; _sheet.IsReadOnly = false; UpdateIcons(); Update();
    }
}
