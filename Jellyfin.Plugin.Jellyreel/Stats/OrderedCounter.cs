using System.Collections.Generic;
using System.Linq;

namespace Jellyfin.Plugin.Jellyreel.Stats;

/// <summary>
/// Counts that remember insertion order. Ties keep the first key seen, matching
/// Python's stable <c>sorted(..., reverse=True)</c> (and <c>Counter.most_common(1)</c>, which is <c>max</c>).
/// </summary>
internal sealed class OrderedCounter<T> where T : notnull
{
    private readonly Dictionary<T, double> _values = new();

    public double this[T key] => _values.GetValueOrDefault(key);

    public int Count => _values.Count;

    public bool Contains(T key) => _values.ContainsKey(key);

    public IEnumerable<T> Keys => _values.Keys;

    public void Add(T key, double amount)
    {
        _values.TryGetValue(key, out var current);
        _values[key] = current + amount;
    }

    public IEnumerable<KeyValuePair<T, double>> MostCommon(int? take = null)
    {
        IEnumerable<KeyValuePair<T, double>> ordered = _values.OrderByDescending(kv => kv.Value);
        return take is int n ? ordered.Take(n) : ordered;
    }
}
