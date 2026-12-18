using System.Diagnostics.CodeAnalysis;

namespace WowUI.Lucide.Icons;

/// <summary>
/// Lightweight, thread-safe, Native AOT tree-shakeable subset registry mapping kebab-case Lucide names
/// and custom aliases to <see cref="LucideIconData"/> instances without referencing the full 2,199-icon catalog.
/// Only icons explicitly registered by the application are retained by ILLink / Native AOT.
/// </summary>
public sealed class LucideIconRegistry
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, LucideIconData> _entries;

    /// <summary>Creates an empty icon subset registry.</summary>
    public LucideIconRegistry()
        : this(capacity: 0)
    {
    }

    /// <summary>Creates an empty icon subset registry with an initial hash-table capacity.</summary>
    public LucideIconRegistry(int capacity)
    {
        if (capacity < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), capacity, "Registry capacity must be non-negative.");
        }

        _entries = new Dictionary<string, LucideIconData>(capacity, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Total number of registered canonical names and aliases in this registry.</summary>
    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>
    /// Creates a new <see cref="LucideIconRegistry"/> pre-populated with <paramref name="icons"/>,
    /// keyed by each icon's canonical <see cref="LucideIconData.Name"/>.
    /// </summary>
    public static LucideIconRegistry Create(params ReadOnlySpan<LucideIconData> icons)
    {
        var registry = new LucideIconRegistry(icons.Length);
        for (var i = 0; i < icons.Length; i++)
        {
            var icon = icons[i];
            ArgumentNullException.ThrowIfNull(icon);
            registry._entries[icon.Name] = icon;
        }
        return registry;
    }

    /// <summary>
    /// Registers (or replaces) <paramref name="data"/> under its canonical <see cref="LucideIconData.Name"/>.
    /// </summary>
    public LucideIconRegistry Register(LucideIconData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        lock (_lock)
        {
            _entries[data.Name] = data;
        }
        return this;
    }

    /// <summary>
    /// Registers (or replaces) <paramref name="data"/> under an explicit case-insensitive <paramref name="alias"/>.
    /// </summary>
    public LucideIconRegistry Register(string alias, LucideIconData data)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        ArgumentNullException.ThrowIfNull(data);

        var normalized = alias.Trim();
        lock (_lock)
        {
            _entries[normalized] = data;
        }
        return this;
    }

    /// <summary>
    /// Attempts to resolve <paramref name="name"/> (case-insensitive, surrounding whitespace ignored)
    /// against this subset registry with zero heap allocation on the lookup path.
    /// </summary>
    public bool TryGet(string? name, [NotNullWhen(true)] out LucideIconData? data)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            data = null;
            return false;
        }

        var trimmed = name.AsSpan().Trim();
        lock (_lock)
        {
            var lookup = _entries.GetAlternateLookup<ReadOnlySpan<char>>();
            return lookup.TryGetValue(trimmed, out data);
        }
    }

    /// <summary>Returns <see langword="true"/> when <paramref name="name"/> is registered in this registry.</summary>
    public bool Contains(string? name) => TryGet(name, out _);
}
