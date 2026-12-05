// Author: AAmistAI
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace MistUi;

public interface ISearchResultSlot
{
    object? Value { get; }
}

// WPF sees the full logical list. A slot keeps its identity while its content loads.
public sealed class VirtualSearchResults<T> : IList where T : class
{
    public const int PageSize = 100;

    public sealed class Slot : INotifyPropertyChanged, ISearchResultSlot
    {
        internal Slot(int index) => Index = index;
        public int Index { get; }
        public T? Row { get; private set; }
        object? ISearchResultSlot.Value => Row;
        public event PropertyChangedEventHandler? PropertyChanged;

        internal void Set(T row)
        {
            Row = row;
            PropertyChanged?.Invoke(this, new(nameof(Row)));
        }
    }

    private readonly Dictionary<int, Slot> _slots = new();
    private readonly Dictionary<int, Task> _pending = new();
    private readonly HashSet<int> _loaded = new();
    private readonly Func<int, Task<IReadOnlyList<T>>> _fetch;
    private readonly Action<Exception> _onError;
    private (double Offset, double Length)? _nextViewport;
    private bool _loadingViewport;

    public VirtualSearchResults(long count, IReadOnlyList<T> firstPage,
        Func<int, Task<IReadOnlyList<T>>> fetch, Action<Exception> onError)
    {
        Count = checked((int)count);
        _fetch = fetch;
        _onError = onError;
        Store(1, firstPage);
    }

    public Slot? Find(Predicate<T> match) => _slots.Values.FirstOrDefault(s => s.Row is { } row && match(row));
    public void Update(Predicate<T> match, T row) => Find(match)?.Set(row);

    public async Task LoadViewportAsync(ScrollChangedEventArgs e)
    {
        if (e.ViewportHeight <= 0) return;
        _nextViewport = (e.VerticalOffset, e.ViewportHeight);
        if (_loadingViewport) return;
        _loadingViewport = true;
        try
        {
            // Let a fast thumb drag replace queued positions instead of fetching each one.
            await Task.Yield();
            while (_nextViewport is { } view)
            {
                _nextViewport = null;
                await LoadRangeAsync(view.Offset, view.Length);
            }
        }
        finally { _loadingViewport = false; }
    }

    public Task LoadRangeAsync(double offset, double length = 1)
    {
        if (Count == 0) return Task.CompletedTask;
        var first = Math.Clamp((int)offset, 0, Count - 1);
        var last = Math.Clamp((int)Math.Ceiling(offset + length) - 1, first, Count - 1);
        return Task.WhenAll(Enumerable.Range(first / PageSize + 1, last / PageSize - first / PageSize + 1).Select(LoadPageAsync));
    }

    private Task LoadPageAsync(int page)
    {
        if (_loaded.Contains(page)) return Task.CompletedTask;
        if (_pending.TryGetValue(page, out var pending)) return pending;
        return _pending[page] = FetchAsync(page);
    }

    private async Task FetchAsync(int page)
    {
        await Task.Yield();
        try { Store(page, await _fetch(page)); }
        catch (Exception ex) { _onError(ex); }
        finally { _pending.Remove(page); }
    }

    private void Store(int page, IReadOnlyList<T> rows)
    {
        var offset = (page - 1) * PageSize;
        for (var i = 0; i < rows.Count && offset + i < Count; i++) Get(offset + i).Set(rows[i]);
        _loaded.Add(page);
    }

    private Slot Get(int index)
    {
        if ((uint)index >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(index));
        if (!_slots.TryGetValue(index, out var slot)) _slots[index] = slot = new(index);
        return slot;
    }

    public int Count { get; }
    public bool IsReadOnly => true;
    public bool IsFixedSize => true;
    public bool IsSynchronized => false;
    public object SyncRoot => this;
    public object? this[int index] { get => Get(index); set => throw new NotSupportedException(); }
    public int IndexOf(object? value) => value is Slot slot && _slots.TryGetValue(slot.Index, out var owned)
        && ReferenceEquals(slot, owned) ? slot.Index : -1;
    public bool Contains(object? value) => IndexOf(value) >= 0;
    public IEnumerator GetEnumerator() { for (var i = 0; i < Count; i++) yield return Get(i); }
    public void CopyTo(Array array, int index) { for (var i = 0; i < Count; i++) array.SetValue(Get(i), index + i); }
    public int Add(object? value) => throw new NotSupportedException();
    public void Clear() => throw new NotSupportedException();
    public void Insert(int index, object? value) => throw new NotSupportedException();
    public void Remove(object? value) => throw new NotSupportedException();
    public void RemoveAt(int index) => throw new NotSupportedException();
}
