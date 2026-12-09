// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System.Collections;

namespace Azure.Functions.Sdk.Metadata;

/// <summary>
/// A simple dictionary which preserves insertion order, even after removals.
/// </summary>
/// <remarks>
/// Binding metadata ordering is preserved in the generated json, so this is used instead of
/// <see cref="Dictionary{TKey, TValue}"/>, which may re-use slots after a removal.
/// </remarks>
internal sealed class OrderedMap : IDictionary<string, object>
{
    private readonly List<string> _keys = [];
    private readonly Dictionary<string, object> _values = new(StringComparer.Ordinal);

    public object this[string key]
    {
        get => _values[key];
        set
        {
            if (!_values.ContainsKey(key))
            {
                _keys.Add(key);
            }

            _values[key] = value;
        }
    }

    public ICollection<string> Keys => _keys.AsReadOnly();

    public ICollection<object> Values => _keys.Select(k => _values[k]).ToList();

    public int Count => _keys.Count;

    public bool IsReadOnly => false;

    public void Add(string key, object value)
    {
        _values.Add(key, value);
        _keys.Add(key);
    }

    public void Add(KeyValuePair<string, object> item) => Add(item.Key, item.Value);

    public void Clear()
    {
        _keys.Clear();
        _values.Clear();
    }

    public bool Contains(KeyValuePair<string, object> item)
        => _values.TryGetValue(item.Key, out object? value) && Equals(value, item.Value);

    public bool ContainsKey(string key) => _values.ContainsKey(key);

    public void CopyTo(KeyValuePair<string, object>[] array, int arrayIndex)
    {
        foreach (KeyValuePair<string, object> pair in this)
        {
            array[arrayIndex++] = pair;
        }
    }

    public IEnumerator<KeyValuePair<string, object>> GetEnumerator()
    {
        foreach (string key in _keys)
        {
            yield return new(key, _values[key]);
        }
    }

    public bool Remove(string key)
    {
        if (_values.Remove(key))
        {
            _keys.Remove(key);
            return true;
        }

        return false;
    }

    public bool Remove(KeyValuePair<string, object> item) => Contains(item) && Remove(item.Key);

    public bool TryGetValue(string key, out object value)
        => _values.TryGetValue(key, out value!);

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
