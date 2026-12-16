namespace WowUI.Core;

/// <summary>
/// Zero-reflection typed state container preserving component state across Debug Hot Reload remounts.
/// </summary>
public sealed class HotReloadStateBag
{
    private readonly Dictionary<string, object?> _entries = new(StringComparer.Ordinal);

    /// <summary>Number of stored state entries.</summary>
    public int Count => _entries.Count;

    /// <summary>Stores a typed value under <paramref name="key"/>.</summary>
    public void Set<T>(string key, T value)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        _entries[key] = value;
    }

    /// <summary>Attempts to read a value stored under <paramref name="key"/> with matching type <typeparamref name="T"/>.</summary>
    public bool TryGet<T>(string key, out T value)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        if (_entries.TryGetValue(key, out var raw) && raw is T typed)
        {
            value = typed;
            return true;
        }

        value = default!;
        return false;
    }

    /// <summary>Reads a typed value under <paramref name="key"/>, or returns <paramref name="fallback"/> if absent or incompatible.</summary>
    public T GetOrDefault<T>(string key, T fallback)
        => TryGet<T>(key, out var value) ? value : fallback;

    /// <summary>Removes an entry by key.</summary>
    public bool Remove(string key) => _entries.Remove(key);

    /// <summary>Clears all entries in this bag.</summary>
    public void Clear() => _entries.Clear();
}

/// <summary>
/// Optional opt-in contract allowing components to preserve state across Debug Hot Reload remounts
/// without reflection and without taking a dependency on WowUI.HotReload.
/// </summary>
public interface IHotReloadState
{
    /// <summary>Captures component state into <paramref name="state"/> immediately before unmount.</summary>
    void CaptureHotReloadState(HotReloadStateBag state);

    /// <summary>Restores previously captured state from <paramref name="state"/> immediately before mount.</summary>
    void RestoreHotReloadState(HotReloadStateBag state);
}
