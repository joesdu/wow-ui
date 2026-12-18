using System.Collections.Concurrent;

namespace WowUI.Core;

/// <summary>
/// Thread-safe global intern table mapping normalized CSS <c>font-family</c> strings to compact 16-bit atoms
/// (<c>0</c> = unset/default, valid atoms start at <c>1</c>).
/// <see cref="Resolve"/> is 100% lock-free, O(1), and zero-allocation on layout and rendering hot paths.
/// </summary>
public static class FontFamilyAtomRegistry
{
    private static readonly Lock s_writeLock = new();
    private static readonly ConcurrentDictionary<string, ushort> s_familyToAtom = new(StringComparer.OrdinalIgnoreCase);
    private static string?[] s_atomToFamily = new string?[64];
    private static int s_nextAtom;

    /// <summary>
    /// Normalizes and interns <paramref name="fontFamily"/> into a non-zero 16-bit atom,
    /// returning <c>0</c> when <paramref name="fontFamily"/> is <see langword="null"/>, empty, or whitespace.
    /// Deduplicates case-insensitively while preserving the canonical first-interned spelling.
    /// </summary>
    public static ushort Intern(string? fontFamily)
    {
        var normalized = Normalize(fontFamily);
        if (normalized is null)
        {
            return 0;
        }

        if (s_familyToAtom.TryGetValue(normalized, out var existing))
        {
            return existing;
        }

        lock (s_writeLock)
        {
            if (s_familyToAtom.TryGetValue(normalized, out existing))
            {
                return existing;
            }

            if (s_nextAtom >= ushort.MaxValue)
            {
                throw new InvalidOperationException(
                    $"FontFamilyAtomRegistry exceeded maximum 16-bit capacity ({ushort.MaxValue} unique font families).");
            }

            var atom = (ushort)(++s_nextAtom);
            var table = s_atomToFamily;
            if (atom >= table.Length)
            {
                var newLength = Math.Min(ushort.MaxValue + 1, table.Length * 2);
                var grown = new string?[newLength];
                Array.Copy(table, grown, table.Length);
                grown[atom] = normalized;
                Volatile.Write(ref s_atomToFamily, grown);
            }
            else
            {
                Volatile.Write(ref table[atom], normalized);
            }

            s_familyToAtom[normalized] = atom;
            return atom;
        }
    }

    /// <summary>
    /// Looks up an already-interned atom for <paramref name="fontFamily"/> without inserting a new entry.
    /// </summary>
    public static bool TryGetAtom(string? fontFamily, out ushort atom)
    {
        var normalized = Normalize(fontFamily);
        if (normalized is null)
        {
            atom = 0;
            return false;
        }

        return s_familyToAtom.TryGetValue(normalized, out atom);
    }

    /// <summary>
    /// Resolves a previously interned <paramref name="atom"/> back to its canonical font-family string,
    /// or <see langword="null"/> when <paramref name="atom"/> is <c>0</c> or unknown.
    /// Guaranteed lock-free, O(1), and zero-allocation.
    /// </summary>
    public static string? Resolve(ushort atom)
    {
        if (atom == 0)
        {
            return null;
        }

        var table = Volatile.Read(ref s_atomToFamily);
        return (uint)atom < (uint)table.Length ? Volatile.Read(ref table[atom]) : null;
    }

    private static string? Normalize(string? fontFamily)
    {
        if (string.IsNullOrWhiteSpace(fontFamily))
        {
            return null;
        }

        var span = fontFamily.AsSpan().Trim();
        if (span.IsEmpty)
        {
            return null;
        }

        // Strip matching outer quotes for single-family names (e.g. "'Segoe Fluent Icons'"),
        // while keeping comma-separated CSS stacks intact (e.g. "'Segoe Fluent Icons', sans-serif").
        if (span.IndexOf(',') < 0)
        {
            while (span.Length >= 2
                && ((span[0] == '"' && span[^1] == '"') || (span[0] == '\'' && span[^1] == '\'')))
            {
                span = span[1..^1].Trim();
            }
        }

        if (span.IsEmpty)
        {
            return null;
        }

        return span.Length == fontFamily.Length ? fontFamily : span.ToString();
    }
}
