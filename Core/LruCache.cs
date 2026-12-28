using System.Diagnostics.CodeAnalysis;

namespace WindowsDock.Core;

/// <summary>
/// 定容量 LRU 内存缓存（线程安全）：头部是最久未用，尾部是最近使用。
/// 容量满时淘汰头部最旧项——避免无上限字典把几百张图标位图永久钉在进程里。
/// </summary>
internal sealed class LruCache<TKey, TValue> where TKey : notnull
{
    readonly int _capacity;
    readonly object _gate = new();
    readonly LinkedList<TKey> _order = new();
    readonly Dictionary<TKey, LinkedListNode<TKey>> _nodes;
    readonly Dictionary<TKey, TValue> _values;

    public LruCache(int capacity, IEqualityComparer<TKey>? comparer = null)
    {
        if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
        _capacity = capacity;
        _nodes = new Dictionary<TKey, LinkedListNode<TKey>>(comparer);
        _values = new Dictionary<TKey, TValue>(comparer);
    }

    public int Count
    {
        get { lock (_gate) return _order.Count; }
    }

    public bool TryGet(TKey key, [MaybeNullWhen(false)] out TValue value)
    {
        lock (_gate)
        {
            if (_nodes.TryGetValue(key, out var node))
            {
                _order.Remove(node);
                _order.AddLast(node);
                value = _values[key]!;
                return true;
            }
            value = default;
            return false;
        }
    }

    public void Set(TKey key, TValue value)
    {
        lock (_gate)
        {
            if (_nodes.TryGetValue(key, out var existing))
            {
                _order.Remove(existing);
                _order.AddLast(existing);
                _values[key] = value;
                return;
            }
            var node = _order.AddLast(key);
            _nodes[key] = node;
            _values[key] = value;
            while (_order.Count > _capacity)
            {
                var oldest = _order.First!;
                _order.RemoveFirst();
                _nodes.Remove(oldest.Value);
                _values.Remove(oldest.Value);
            }
        }
    }

    public bool Remove(TKey key)
    {
        lock (_gate)
        {
            if (!_nodes.Remove(key, out var node)) return false;
            _order.Remove(node);
            _values.Remove(key);
            return true;
        }
    }

    /// <summary>按条件删一批键，返回删除数量（例如按目标前缀作废某条应用的缓存）。</summary>
    public int RemoveWhere(Func<TKey, bool> predicate)
    {
        lock (_gate)
        {
            var doomed = _values.Keys.Where(predicate).ToList();
            foreach (var key in doomed)
            {
                if (!_nodes.Remove(key, out var node)) continue;
                _order.Remove(node);
                _values.Remove(key);
            }
            return doomed.Count;
        }
    }

    /// <summary>把数量压到 <paramref name="maxEntries"/> 以内（优先保留最近用的），返回淘汰数量。</summary>
    public int TrimTo(int maxEntries)
    {
        if (maxEntries < 0) maxEntries = 0;
        lock (_gate)
        {
            int removed = 0;
            while (_order.Count > maxEntries)
            {
                var oldest = _order.First!;
                _order.RemoveFirst();
                _nodes.Remove(oldest.Value);
                _values.Remove(oldest.Value);
                removed++;
            }
            return removed;
        }
    }

    /// <summary>当前键的快照（由新到旧或按插入顺序不影响调用方逐项处理）。</summary>
    public List<TKey> SnapshotKeys()
    {
        lock (_gate) return _order.ToList();
    }
}
