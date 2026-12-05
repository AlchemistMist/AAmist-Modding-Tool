// Author: AAmistAI
using MistCore.Localisation;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MistCore.DataWindow;
using MistModules.Contracts;
using MistModules.Items.Services;

namespace MistModules.Items.Layout;

public partial class ItemsView
{
    private readonly ObservableCollection<SearchRow> _pins = [];
    private readonly ITextClipboard _clipboard;
    private bool _selectedFromPins;

    private void Pin_Click(object sender, RoutedEventArgs e)
    {
        if (_selectionOnly)
        {
            if (Results.SelectedItem is MistUi.VirtualSearchResults<SearchRow>.Slot { Row: { } selected } && !_pins.Any(p => p.Id == selected.Id)) { _pins.Add(selected); UpdateControls(); }
            return;
        }
        if (_detail is null || _pins.Any(p => p.Id == _detail.Id)) return;
        var values = _detail.Records[0].Values;
        var row = new ItemRow(_detail.Id, _detail.Name, Convert.ToInt64(values["impl_id"]),
            Convert.ToInt64(values["category_id"]), Convert.ToInt64(values["level"]),
            values.GetValueOrDefault("icon_id") is { } icon ? Convert.ToInt64(icon) : null);
        _pins.Add(new SearchRow(row, DetailIcon.Source as BitmapSource));
        UpdateControls();
        Status.Text = UiText.Format("Items.PinnedItemStatus", _detail.Id);
    }

    private async void PinnedResults_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_settingSelection || PinnedResults.SelectedItem is not SearchRow row) return;
        await SelectItemAsync(row, fromPins: true);
    }

    private async Task SelectItemAsync(SearchRow row, bool fromPins)
    {
        if (SelectedItemId != row.Id && !CanLeaveItem())
        {
            RestoreSelection();
            return;
        }
        _selectedFromPins = fromPins;
        _settingSelection = true;
        if (fromPins) Results.SelectedItem = null;
        else PinnedResults.SelectedItem = null;
        _settingSelection = false;
        if (SelectedItemId != row.Id) await LoadItemAsync(row.Id);
        UpdateControls();
    }

    private void RestoreSelection()
    {
        _settingSelection = true;
        Results.SelectedItem = _selectedFromPins ? null : _results?.Find(r => r.Id == SelectedItemId);
        PinnedResults.SelectedItem = _selectedFromPins ? _pins.FirstOrDefault(r => r.Id == SelectedItemId) : null;
        _settingSelection = false;
    }

    private void Unpin_Click(object sender, RoutedEventArgs e)
    {
        if (PinnedResults.SelectedItem is not SearchRow row) return;
        if (_selectedFromPins && SelectedItemId == row.Id && !CanLeaveItem()) return;
        _settingSelection = true;
        _pins.Remove(row);
        PinnedResults.SelectedItem = null;
        _settingSelection = false;
        if (_selectedFromPins && SelectedItemId == row.Id)
        {
            _selectedFromPins = false;
            ShowDetail(null);
        }
        UpdateControls();
    }

    private void CopyPinned_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _clipboard.SetText(PinnedReferenceText.Format(_pins.Select(p => new PinnedReference("items", p.Id))));
            Status.Text = UiText.Format("Items.CopiedPinnedItemIdsStatus", _pins.Count);
        }
        catch (Exception ex) { Status.Text = UiText.Format("Items.CouldNotCopyPinnedItemIdsError", ex.Message); }
    }

    private void ClearPinned_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || (_selectedFromPins && !CanLeaveItem())) return;
        _settingSelection = true;
        _pins.Clear();
        PinnedResults.SelectedItem = null;
        _settingSelection = false;
        if (_selectedFromPins)
        {
            _selectedFromPins = false;
            ShowDetail(null);
        }
        UpdateControls();
        Status.Text = UiText.Get("Items.ClearedPinnedItemsStatus");
    }

    private async void PastePinned_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var references = PinnedReferenceText.Parse(_clipboard.GetText());
            if (references.Any(r => !string.Equals(r.Table, "items", StringComparison.OrdinalIgnoreCase)))
                throw new FormatException(UiText.Get("Items.InvalidPinnedTableError"));
            if (references.Count == 0) { Status.Text = UiText.Get("Items.NoPinnedItemsInClipboardStatus"); return; }
            var existing = _pins.Select(p => p.Id).ToHashSet();
            var ids = references.Select(r => r.Id).Distinct().Where(id => !existing.Contains(id)).ToList();
            if (ids.Count == 0) { Status.Text = UiText.Get("Items.ItemsAlreadyPinnedStatus"); return; }
            SetBusy(true);
            var added = await RestorePinsAsync(ids);
            Status.Text = added < ids.Count ? UiText.Format("Items.AddedPinnedAndMissingCountsStatus", added, ids.Count - added)
                : UiText.Format("Items.AddedPinnedItemCountStatus", added);
        }
        catch (Exception ex) { Status.Text = UiText.Format("Items.CouldNotPastePinnedItemIdsError", ex.Message); }
        finally { SetBusy(false); }
    }

    private async Task<int> RestorePinsAsync(IEnumerable<long> ids)
    {
        var wanted = ids.Distinct().ToList();
        if (wanted.Count == 0) return 0;
        var rows = await Task.Run(() => _service.GetItemsByIds(wanted)
            .Select(r => new SearchRow(r, LoadIcon(r.IconFilename))).ToList());
        var added = 0;
        foreach (var row in rows)
        {
            if (_pins.Any(p => p.Id == row.Id)) continue;
            _pins.Add(row);
            added++;
        }
        UpdateControls();
        return added;
    }

    private void UpdatePinControls()
    {
        PinnedLabel.Text = UiText.Format("Items.PinnedItemCount", _pins.Count);
        PinnedResults.Visibility = _pins.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        PinnedResults.Height = Math.Min(4, _pins.Count) * 42 + 2;
        PinButton.IsEnabled = !_busy && SelectedItemId is { } selectedId && !_pins.Any(p => p.Id == selectedId);
        UnpinButton.IsEnabled = !_busy && PinnedResults.SelectedItem is SearchRow;
        CopyPinnedButton.IsEnabled = !_busy && _pins.Count > 0;
        ClearPinnedButton.IsEnabled = !_busy && _pins.Count > 0;
        PastePinnedButton.IsEnabled = !_busy;
    }

    private void RefreshItemRows()
    {
        if (_detail is null) return;
        var values = _detail.Records[0].Values;
        var iconId = values.GetValueOrDefault("icon_id");
        var filename = _service.GetIconFilename(iconId);
        var updated = new SearchRow(new ItemRow(_detail.Id, _detail.Name, Convert.ToInt64(values["impl_id"]),
            Convert.ToInt64(values["category_id"]), Convert.ToInt64(values["level"]),
            iconId is null ? null : Convert.ToInt64(iconId), filename), LoadIcon(filename));
        _settingSelection = true;
        _results?.Update(r => r.Id == updated.Id, updated);
        for (var i = 0; i < _pins.Count; i++) if (_pins[i].Id == updated.Id) _pins[i] = updated;
        RestoreSelection();
        _settingSelection = false;
        DetailIcon.Source = updated.Icon;
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject element)
    {
        if (element is ScrollViewer viewer) return viewer;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            if (FindScrollViewer(VisualTreeHelper.GetChild(element, i)) is { } found) return found;
        return null;
    }

    private sealed class WindowsTextClipboard : ITextClipboard
    {
        public string GetText() => Clipboard.GetText();
        public void SetText(string text) => Clipboard.SetText(text);
    }
}
