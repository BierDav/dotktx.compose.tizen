using System.Collections;
using System.Linq;

namespace System.Collections.Generic;

/// <summary>
/// .NET 9's insertion-ordered dictionary for .NET 8 (DotKt's LinkedHashMap is built on it). Same name and
/// namespace, so retargeted assemblies only change the reference's scope to DotKt.Net8Shim.
/// </summary>
public class OrderedDictionary<TKey, TValue> :
    IDictionary<TKey, TValue>, IReadOnlyDictionary<TKey, TValue>,
    IList<KeyValuePair<TKey, TValue>>, IReadOnlyList<KeyValuePair<TKey, TValue>>
    where TKey : notnull
{
    private readonly List<KeyValuePair<TKey, TValue>> entries;
    private readonly Dictionary<TKey, int> index;

    public OrderedDictionary() : this(0, null) { }
    public OrderedDictionary(int capacity) : this(capacity, null) { }
    public OrderedDictionary(IEqualityComparer<TKey> comparer) : this(0, comparer) { }
    public OrderedDictionary(int capacity, IEqualityComparer<TKey> comparer)
    {
        entries = new List<KeyValuePair<TKey, TValue>>(capacity);
        index = new Dictionary<TKey, int>(capacity, comparer);
    }
    public OrderedDictionary(IEnumerable<KeyValuePair<TKey, TValue>> collection) : this(0, null)
    {
        foreach (var kv in collection) Add(kv.Key, kv.Value);
    }

    public IEqualityComparer<TKey> Comparer => index.Comparer;
    public int Count => entries.Count;
    public bool IsReadOnly => false;
    public int Capacity => entries.Capacity;

    public TValue this[TKey key]
    {
        get => index.TryGetValue(key, out var i) ? entries[i].Value : throw new KeyNotFoundException();
        set
        {
            if (index.TryGetValue(key, out var i)) entries[i] = new(entries[i].Key, value);
            else Add(key, value);
        }
    }

    public KeyValuePair<TKey, TValue> GetAt(int i) => entries[i];
    public void SetAt(int i, TValue value) => entries[i] = new(entries[i].Key, value);
    public int IndexOf(TKey key) => index.TryGetValue(key, out var i) ? i : -1;

    public ICollection<TKey> Keys => entries.Select(e => e.Key).ToList();
    public ICollection<TValue> Values => entries.Select(e => e.Value).ToList();
    IEnumerable<TKey> IReadOnlyDictionary<TKey, TValue>.Keys => Keys;
    IEnumerable<TValue> IReadOnlyDictionary<TKey, TValue>.Values => Values;

    public void Add(TKey key, TValue value)
    {
        index.Add(key, entries.Count);
        entries.Add(new(key, value));
    }

    public bool TryAdd(TKey key, TValue value)
    {
        if (index.ContainsKey(key)) return false;
        Add(key, value);
        return true;
    }

    public bool ContainsKey(TKey key) => index.ContainsKey(key);
    public bool ContainsValue(TValue value) => entries.Any(e => EqualityComparer<TValue>.Default.Equals(e.Value, value));

    public bool TryGetValue(TKey key, out TValue value)
    {
        if (index.TryGetValue(key, out var i)) { value = entries[i].Value; return true; }
        value = default!;
        return false;
    }

    public bool Remove(TKey key) => Remove(key, out _);

    public bool Remove(TKey key, out TValue value)
    {
        if (!index.TryGetValue(key, out var i)) { value = default!; return false; }
        value = entries[i].Value;
        RemoveAt(i);
        return true;
    }

    public void RemoveAt(int i)
    {
        index.Remove(entries[i].Key);
        entries.RemoveAt(i);
        for (var j = i; j < entries.Count; j++) index[entries[j].Key] = j;
    }

    public void Insert(int i, TKey key, TValue value)
    {
        index.Add(key, i);
        entries.Insert(i, new(key, value));
        for (var j = i + 1; j < entries.Count; j++) index[entries[j].Key] = j;
    }

    public void Clear() { entries.Clear(); index.Clear(); }

    public List<KeyValuePair<TKey, TValue>>.Enumerator GetEnumerator() => entries.GetEnumerator();
    IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => entries.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => entries.GetEnumerator();

    void ICollection<KeyValuePair<TKey, TValue>>.Add(KeyValuePair<TKey, TValue> item) => Add(item.Key, item.Value);
    bool ICollection<KeyValuePair<TKey, TValue>>.Contains(KeyValuePair<TKey, TValue> item) =>
        index.TryGetValue(item.Key, out var i) && EqualityComparer<TValue>.Default.Equals(entries[i].Value, item.Value);
    void ICollection<KeyValuePair<TKey, TValue>>.CopyTo(KeyValuePair<TKey, TValue>[] array, int arrayIndex) => entries.CopyTo(array, arrayIndex);
    bool ICollection<KeyValuePair<TKey, TValue>>.Remove(KeyValuePair<TKey, TValue> item) =>
        ((ICollection<KeyValuePair<TKey, TValue>>)this).Contains(item) && Remove(item.Key);

    KeyValuePair<TKey, TValue> IList<KeyValuePair<TKey, TValue>>.this[int i] { get => entries[i]; set => throw new NotSupportedException(); }
    KeyValuePair<TKey, TValue> IReadOnlyList<KeyValuePair<TKey, TValue>>.this[int i] => entries[i];
    int IList<KeyValuePair<TKey, TValue>>.IndexOf(KeyValuePair<TKey, TValue> item) => IndexOf(item.Key);
    void IList<KeyValuePair<TKey, TValue>>.Insert(int i, KeyValuePair<TKey, TValue> item) => Insert(i, item.Key, item.Value);
}
