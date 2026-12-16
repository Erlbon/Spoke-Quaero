using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace Quaero;

/// <summary>
/// The grid's rows (3325A): the list reports the whole result's count, and fetches a page of rows only when the grid
/// asks for a row in it. Only the pages last used are held, so a result of millions of rows costs a few thousand.
/// The grid's own sorting is off (sorting is the SQL's ORDER BY), since sorting would read every row.
/// </summary>
public sealed class RowPages : IList
{
    public const int PageSize = 500;
    public const int PagesHeld = 8;

    private readonly Func<long, int, object?[][]> _fetch;
    private readonly int _count;
    private readonly Dictionary<long, object?[][]> _pages = new();
    private readonly LinkedList<long> _used = new();

    public RowPages(long count, Func<long, int, object?[][]> fetch)
    {
        // WPF's list views count in int; a larger result shows its first 2^31 - 1 rows and the full count in the status line
        _count = (int)Math.Min(count, int.MaxValue);
        _fetch = fetch;
    }

    public int PagesInMemory => _pages.Count;

    public object? this[int index]
    {
        get
        {
            if (index < 0 || index >= _count) throw new ArgumentOutOfRangeException(nameof(index));
            long page = index / PageSize;
            if (_pages.TryGetValue(page, out var rows)) _used.Remove(page);
            else
            {
                rows = _fetch(page * PageSize, PageSize);
                _pages[page] = rows;
                if (_pages.Count > PagesHeld)
                {
                    _pages.Remove(_used.Last!.Value);
                    _used.RemoveLast();
                }
            }
            _used.AddFirst(page);
            return rows[index % PageSize];
        }
        set => throw new NotSupportedException();
    }

    public int Count => _count;

    public int IndexOf(object? value)
    {
        foreach (var (page, rows) in _pages)
        {
            var i = Array.IndexOf(rows, value);
            if (i >= 0) return (int)(page * PageSize + i);
        }
        return -1;
    }

    public bool Contains(object? value) => IndexOf(value) >= 0;

    public IEnumerator GetEnumerator() => Enumerable.Range(0, _count).Select(i => this[i]).GetEnumerator();

    public bool IsReadOnly => true;
    public bool IsFixedSize => true;
    public bool IsSynchronized => false;
    public object SyncRoot => this;
    public int Add(object? value) => throw new NotSupportedException();
    public void Clear() => throw new NotSupportedException();
    public void Insert(int index, object? value) => throw new NotSupportedException();
    public void Remove(object? value) => throw new NotSupportedException();
    public void RemoveAt(int index) => throw new NotSupportedException();
    public void CopyTo(Array array, int index) => throw new NotSupportedException();
}
