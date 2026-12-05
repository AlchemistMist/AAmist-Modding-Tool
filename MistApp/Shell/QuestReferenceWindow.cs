// Author: AAmistAI
using MistCore.Localisation;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using MistCore.Db.Game.Editing;
using MistModules.Quests.Services;

namespace MistApp.Shell;

/// <summary>Searchable reference choice. One scrolling list, 500 rows per read.</summary>
public sealed class QuestReferenceWindow : Window
{
    private readonly QuestsService _service;
    private readonly string _table;
    private readonly TextBox _query = new();
    private readonly DataGrid _list = new() { IsReadOnly = true, AutoGenerateColumns = false, SelectionMode = DataGridSelectionMode.Single };
    private readonly ObservableCollection<EntitySearchRow> _rows = [];
    private readonly TextBlock _status = new();
    private bool _busy, _more;
    private long _total;
    private string _applied = "";
    public long? SelectedId { get; private set; }
    public QuestReferenceWindow(QuestsService service, string table)
    {
        _service = service; _table = table; Title = UiText.Format("Quests.ChooseReferenceWindowTitle", QuestsService.ReferenceTableLabel(table)); Width = 620; Height = 650; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new DockPanel { Margin = new Thickness(12) }; var top = new StackPanel();
        top.Children.Add(_query); var search = new Button { Content = UiText.Get("Common.Search"), Margin = new Thickness(0, 6, 0, 6) }; top.Children.Add(search); top.Children.Add(_status);
        DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        var choose = new Button { Content = UiText.Get("Quests.UseSelectedQuestReferenceButton"), Margin = new Thickness(0, 6, 0, 0) }; DockPanel.SetDock(choose, Dock.Bottom); root.Children.Add(choose);
        _list.Columns.Add(new DataGridTextColumn { Header = UiText.Get("Common.Id"), Binding = new Binding("Id"), Width = 85 });
        _list.Columns.Add(new DataGridTextColumn { Header = UiText.Get("Common.Name"), Binding = new Binding("Name"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        _list.ItemsSource = _rows; root.Children.Add(_list); Content = root;
        search.Click += async (_, _) => await Search(false);
        _query.KeyDown += async (_, e) => { if (e.Key == Key.Enter) { await Search(false); e.Handled = true; } };
        choose.Click += (_, _) => Choose(); _list.MouseDoubleClick += (_, _) => Choose();
        _list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(async (_, e) => { if (_more && !_busy && e.VerticalChange > 0 && e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 100) await Search(true); }));
        Loaded += async (_, _) => await Search(false);
    }
    private void Choose() { if (_busy || _list.SelectedItem is not EntitySearchRow row) return; SelectedId = row.Id; DialogResult = true; }
    private async Task Search(bool more)
    {
        if (_busy) return; _busy = true;
        try
        {
            if (!more) _applied = _query.Text;
            var after = more && _rows.Count > 0 ? _rows[^1].Id : (long?)null;
            var page = await Task.Run(() => _service.SearchReferences(_table, _applied, after));
            if (!more) { _rows.Clear(); _total = page.Total; }
            foreach (var row in page.Rows) _rows.Add(row); _more = page.Rows.Count == 500 && _rows.Count < _total;
            _status.Text = UiText.Format("Quests.ReferenceMatchesCount", _rows.Count, _total);
        }
        catch (Exception ex) { _status.Text = UiText.Format("Quests.SearchQuestReferencesError", ex.Message); }
        finally { _busy = false; }
    }
}
