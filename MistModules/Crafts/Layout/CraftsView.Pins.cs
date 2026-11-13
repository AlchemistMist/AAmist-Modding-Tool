// Author: AAmistAI
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using MistCore.DataWindow;
using MistModules.Contracts;

namespace MistModules.Crafts.Layout;

public partial class CraftsView
{
    private readonly ObservableCollection<SearchRow> _pins = [];
    private readonly ITextClipboard _clipboard;
    private bool _selectedFromPins;

    private async void Pin_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _detail is null || _detail.IsNew || _pins.Any(p => p.Id == _detail.Id)) return;
        var id = _detail.Id;
        SetBusy(true);
        try { await RestorePinsAsync([id]); Status.Text = $"Pinned craft {id} in this tab."; }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { SetBusy(false); }
    }

    private async void PinnedResults_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_settingSelection || _busy || PinnedResults.SelectedItem is not SearchRow row) return;
        await SelectCraftAsync(row, fromPins: true);
    }

    private async Task SelectCraftAsync(SearchRow row, bool fromPins)
    {
        if (_detail?.Id != row.Id && !CanLeaveCraft()) { RestoreSelection(); return; }
        _selectedFromPins = fromPins;
        _settingSelection = true;
        if (fromPins) Results.SelectedItem = null;
        else PinnedResults.SelectedItem = null;
        _settingSelection = false;
        if (_detail?.Id != row.Id) await LoadAsync(row.Id);
        UpdateControls();
    }

    private void RestoreSelection()
    {
        _settingSelection = true;
        Results.SelectedItem = _selectedFromPins ? null
            : (Results.ItemsSource as IEnumerable<SearchRow>)?.FirstOrDefault(r => r.Id == _detail?.Id);
        PinnedResults.SelectedItem = _selectedFromPins ? _pins.FirstOrDefault(r => r.Id == _detail?.Id) : null;
        _settingSelection = false;
    }

    private void Unpin_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || PinnedResults.SelectedItem is not SearchRow row) return;
        if (_selectedFromPins && !CanLeaveCraft()) return;
        _settingSelection = true;
        _pins.Remove(row);
        PinnedResults.SelectedItem = null;
        _settingSelection = false;
        if (_selectedFromPins) { _selectedFromPins = false; ShowDetail(null); }
        UpdateControls();
    }

    private void ClearPinned_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || (_selectedFromPins && !CanLeaveCraft())) return;
        _settingSelection = true;
        _pins.Clear();
        PinnedResults.SelectedItem = null;
        _settingSelection = false;
        if (_selectedFromPins) { _selectedFromPins = false; ShowDetail(null); }
        UpdateControls();
        Status.Text = "Cleared all pinned crafts.";
    }

    private void CopyPinned_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _clipboard.SetText(PinnedReferenceText.Format(_pins.Select(p => new PinnedReference("crafts", p.Id))));
            Status.Text = $"Copied {_pins.Count:N0} pinned craft IDs.";
        }
        catch (Exception ex) { Status.Text = $"Could not copy pins: {ex.Message}"; }
    }

    private async void PastePinned_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        try
        {
            var references = PinnedReferenceText.Parse(_clipboard.GetText());
            if (references.Any(r => !string.Equals(r.Table, "crafts", StringComparison.OrdinalIgnoreCase)))
                throw new FormatException("Crafts only accepts (crafts, id) entries. No pins were added.");
            var ids = references.Select(r => r.Id).Distinct().Where(id => _pins.All(p => p.Id != id)).ToList();
            if (ids.Count == 0) { Status.Text = "The clipboard contains no new craft pins."; return; }
            SetBusy(true);
            var added = await RestorePinsAsync(ids);
            Status.Text = $"Added {added:N0} pins." + (added < ids.Count ? $" {ids.Count - added:N0} craft IDs were not found." : "");
        }
        catch (Exception ex) { Status.Text = $"Could not paste pins: {ex.Message}"; }
        finally { SetBusy(false); }
    }

    private async Task<int> RestorePinsAsync(IEnumerable<long> ids)
    {
        var wanted = ids.Distinct().ToList();
        if (wanted.Count == 0) return 0;
        var rows = await Task.Run(() => _service.GetCraftsByIds(wanted).Select(CreateSearchRow).ToList());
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
        PinnedLabel.Text = $"Pinned ({_pins.Count:N0})";
        PinnedResults.Visibility = _pins.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        PinnedResults.Height = Math.Min(4, _pins.Count) * 42 + 2;
        PinnedResults.IsEnabled = !_busy;
        PinButton.IsEnabled = !_busy && _detail is { IsNew: false } && _pins.All(p => p.Id != _detail.Id);
        UnpinButton.IsEnabled = !_busy && PinnedResults.SelectedItem is SearchRow;
        ClearPinnedButton.IsEnabled = CopyPinnedButton.IsEnabled = !_busy && _pins.Count > 0;
        PastePinnedButton.IsEnabled = !_busy;
    }

    private void RefreshCraftRows()
    {
        if (_detail is null || _service.GetCraftsByIds([_detail.Id]).FirstOrDefault() is not { } row) return;
        var updated = CreateSearchRow(row);
        _settingSelection = true;
        for (var i = 0; i < _results.Count; i++) if (_results[i].Id == row.Id) _results[i] = updated;
        for (var i = 0; i < _pins.Count; i++) if (_pins[i].Id == row.Id) _pins[i] = updated;
        RestoreSelection();
        UpdateControls();
    }

    private sealed class WindowsTextClipboard : ITextClipboard
    {
        public string GetText() => Clipboard.GetText();
        public void SetText(string text) => Clipboard.SetText(text);
    }
}
