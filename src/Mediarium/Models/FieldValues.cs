using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace Mediarium.Models;

/// <summary>
/// The values of an item's fields. Scanning and reading files change them in the background while the list is being
/// drawn or searched, so a change never touches what others may be reading: it makes a new copy and puts that in place.
/// </summary>
public sealed class FieldValues : IReadOnlyDictionary<string, List<string>>
{
    private static readonly Dictionary<string, List<string>> None = new();
    private volatile Dictionary<string, List<string>> _now = None;

    public List<string> this[string field]
    {
        get => _now[field];
        set => Change(d => d[field] = value);
    }

    public void Remove(string field) => Change(d => d.Remove(field));
    public void Clear() => _now = None;
    /// <summary>All values at once: nobody sees a half-filled state. The caller must not change the dictionary afterwards.</summary>
    public void Replace(Dictionary<string, List<string>> values) => _now = values.Count == 0 ? None : values;

    private void Change(Action<Dictionary<string, List<string>>> change)
    {
        lock (this)
        {
            var copy = new Dictionary<string, List<string>>(_now);
            change(copy);
            _now = copy;
        }
    }

    public int Count => _now.Count;
    public bool ContainsKey(string field) => _now.ContainsKey(field);
    public bool TryGetValue(string field, [MaybeNullWhen(false)] out List<string> values) => _now.TryGetValue(field, out values);
    public IEnumerable<string> Keys => _now.Keys;
    public IEnumerable<List<string>> Values => _now.Values;
    public IEnumerator<KeyValuePair<string, List<string>>> GetEnumerator() => _now.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>A set of field names, safe to read while it is being changed (see <see cref="FieldValues"/>).</summary>
public sealed class FieldSet : IReadOnlyCollection<string>
{
    private volatile string[] _now = Array.Empty<string>();

    public bool Contains(string field) => Array.IndexOf(_now, field) >= 0;
    public bool Add(string field)
    {
        lock (this)
        {
            if (Contains(field)) return false;
            _now = _now.Append(field).ToArray();
            return true;
        }
    }
    public void Remove(string field) { lock (this) _now = _now.Where(f => f != field).ToArray(); }
    public void Clear() { lock (this) _now = Array.Empty<string>(); }
    public int Count => _now.Length;
    public IEnumerator<string> GetEnumerator() => ((IEnumerable<string>)_now).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
